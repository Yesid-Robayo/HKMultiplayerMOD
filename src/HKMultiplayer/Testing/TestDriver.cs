using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HKMultiplayer.Game;
using HKMultiplayer.Util;
using UnityEngine;

namespace HKMultiplayer.Testing;

/// <summary>
/// Órdenes internas para desarrollar el mod, con los resultados en el ModLog. No se activan en una partida normal.
/// </summary>
internal sealed class TestDriver : MonoBehaviour {
    public const string CommandLineFlag = "-mptest";

    private const string Tag = "[TEST] ";

    private static float _spawnLogUntil;
    private static bool _spawnLogHooked;

    /// <summary>Los golpes al caballero no quitan vida (orden god).</summary>
    private static bool _god;

    /// <summary>Ráfaga de capturas pendiente de que salga del pool un objeto (orden burston).</summary>
    private static string _burstOnPrefab;

    private static string _burstOnName;
    private static int _burstOnCount;
    private static float _burstOnGap;
    private static TestDriver _burstOnInstance;

    /// <summary>Viaje sin puerta de la orden warp.</summary>
    private static readonly HKMultiplayer.Game.Features.SceneTravel Warp = new();

    private string _commandFile;
    private int _processedLines;
    private float _nextPoll;

    /// <summary>Se mira una vez: se pregunta en cada efecto y cada paquete, y leer los argumentos crea memoria.</summary>
    private static readonly bool Enabled = Environment.GetCommandLineArgs().Contains(CommandLineFlag);

    public static bool IsEnabled() => Enabled;

    /// <summary>
    /// Saltar solas las cinemáticas (orden autoskip): la introducción de cada invitado nuevo y las del host tardaban mucho
    /// en saltarse una a una.
    /// </summary>
    public static bool AutoSkip { get; private set; }

    /// <summary>Quién pegó al caballero y si se veía (un golpe de algo que no se dibuja es sospechoso).</summary>
    private static string DescribeSource(GameObject source) {
        if (source == null) {
            return "?";
        }

        var renderer = source.GetComponentInParent<Renderer>();
        var shown = renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy;
        var p = source.transform.position;
        var clip = source.GetComponentInParent<tk2dSpriteAnimator>()?.CurrentClip?.name ?? "-";
        return $"{source.name} ({(shown ? "visible" : "no se dibuja")}, animación {clip}, en ({p.x:0.0},{p.y:0.0}))";
    }

    private void Start() {
        _commandFile = Path.Combine(Application.persistentDataPath, "mp-test.txt");
        InputSimulator.Install();

        // Cada daño que recibe el caballero y qué lo hizo
        On.HeroController.TakeDamage += (orig, self, source, side, amount, hazard) => {
            // Con "god" el golpe se registra pero no quita vida (combates largos); "die" sí mata
            if (_god && amount < 99) {
                Log.Info($"{Tag}golpe sin daño ({amount}) de {DescribeSource(source)}");
                return;
            }

            var health = PlayerData.instance != null ? PlayerData.instance.health : -1;
            orig(self, source, side, amount, hazard);
            var after = PlayerData.instance != null ? PlayerData.instance.health : -1;
            if (after != health) {
                Log.Info($"{Tag}daño {health - after} de {DescribeSource(source)}");
            }
        };

        // Cada enemigo que muere en este PC y desde dónde se llamó (para encontrar muertes que no deberían pasar)
        On.HealthManager.Die += (orig, self, direction, attackType, ignoreEvasion) => {
            if (!self.isDead) {
                var caller = string.Join(" < ", new System.Diagnostics.StackTrace().GetFrames()?.Skip(2).Take(6)
                    .Select(f => f.GetMethod()?.Name) ?? Array.Empty<string>());
                Log.Info($"{Tag}muere {self.name} hp={self.hp} por {caller}");
            }

            // En arenas: si el enemigo tenía su batalla apuntada y cómo cambia su contador de enemigos
            var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance;
            var battle = typeof(HealthManager).GetField("battleScene", flags)?.GetValue(self) as GameObject;
            var notified = typeof(HealthManager).GetField("notifiedBattleScene", flags)?.GetValue(self);
            var killedTo = (typeof(HealthManager).GetField("sendKilledTo", flags)?.GetValue(self) as GameObject) ??
                           typeof(HealthManager).GetField("sendKilledToObject", flags)?.GetValue(self) as GameObject;
            var counter = battle != null ? FSMUtility.LocateFSM(battle, "Battle Control")?.FsmVariables.GetFsmInt("Battle Enemies") : null;
            var before = counter?.Value;
            orig(self, direction, attackType, ignoreEvasion);
            if (battle != null || killedTo != null) {
                Log.Info($"{Tag}arena {self.name}: batalla={(battle != null ? battle.name : "-")} avisado={notified} " +
                         $"contador {before}→{counter?.Value} avisa a={(killedTo != null ? killedTo.name : "-")}");
            }
        };

        // Las órdenes de una ejecución anterior no se repiten
        File.WriteAllText(_commandFile, string.Empty);
        Log.Info($"{Tag}modo de prueba activo; órdenes en {_commandFile}");
    }

    /// <summary>Velocidad del juego pedida con <c>speed</c> (1 = normal).</summary>
    private static float _speed = 1f;

    private void Update() {
        Warp.Update();
        // El juego vuelve a 1 tras cada parón de un golpe (FreezeMoment): se reaplica entonces; en pausa (0), no
        if (!Mathf.Approximately(_speed, 1f) && Mathf.Approximately(Time.timeScale, 1f)) {
            Time.timeScale = _speed;
        }

        if (AutoSkip && GameManager.instance != null && GameManager.instance.inputHandler is { } skipInput &&
            skipInput.skipMode is not (GlobalEnums.SkipPromptMode.NOT_SKIPPABLE or
                GlobalEnums.SkipPromptMode.NOT_SKIPPABLE_DUE_TO_LOADING) && !skipInput.skippingCutscene) {
            skipInput.skippingCutscene = true;
            GameManager.instance.SkipCutscene();
        }

        if (Time.unscaledTime < _nextPoll) {
            return;
        }

        _nextPoll = Time.unscaledTime + 0.5f;
        string[] lines;
        try {
            using var stream = new FileStream(_commandFile, FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            lines = reader.ReadToEnd().Split('\n');
        } catch (IOException) {
            return;
        }

        // La última línea puede estar a medio escribir si no termina en salto de línea
        for (; _processedLines < lines.Length - 1; _processedLines++) {
            var line = lines[_processedLines].Trim();
            if (line.Length == 0 || line.StartsWith("#")) {
                continue;
            }

            try {
                Log.Info($"{Tag}> {line}");
                Execute(line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            } catch (Exception e) {
                Log.Error($"{Tag}'{line}' falló: {e}");
            }
        }
    }

    private void Execute(string[] args) {
        var runner = MultiplayerRunner.Instance;
        var hero = Knight.Instance;
        switch (args[0]) {
            case "host":
                // host <nombre> <puerto> [código]
                runner.Host(args[1], int.Parse(args[2]), args.Length > 3 ? args[3] : null);
                break;
            case "hostworld":
                // hostworld <mundo> <nombre> <puerto> [código] [modo 0 clásico|1 Alma de Acero|2 Buscador de Dioses]: hostea
                // ese mundo coop (lo crea si no existe, con ese modo)
                var world = HKMultiplayer.Game.World.WorldStore.List().FirstOrDefault(w => w.Name == args[1]) ??
                            HKMultiplayer.Game.World.WorldStore.Create(args[1],
                                (HKMultiplayer.Game.World.CoopWorldMode) (args.Length > 5 ? int.Parse(args[5]) : 0));
                runner.HostWorld(world, args[2], int.Parse(args[3]), args.Length > 4 ? args[4] : null);
                break;
            case "writeslot":
                // writeslot <ranura> <id del mundo>: escribe ese mundo en una ranura normal vacía, cifrado como lo guarda el
                // juego (para probar «Desde una partida» en copias sin partidas). No toca una ranura que ya tenga partida
                var slotNumber = int.Parse(args[1]);
                var worldJson = System.IO.File.ReadAllText(System.IO.Path.Combine(System.IO.Path.Combine(
                    HKMultiplayer.Game.World.WorldStore.Root, args[2]), "world.json"));
                Platform.Current.IsSaveSlotInUse(slotNumber, inUse => {
                    if (inUse) {
                        Log.Warn($"{Tag}la ranura {slotNumber} ya tiene partida: no se toca");
                        return;
                    }

                    using var stream = new System.IO.MemoryStream();
                    new System.Runtime.Serialization.Formatters.Binary.BinaryFormatter().Serialize(stream,
                        StringEncrypt.EncryptData(worldJson));
                    Platform.Current.WriteSaveSlot(slotNumber, stream.ToArray(),
                        ok => Log.Info($"{Tag}ranura {slotNumber} escrita: {ok}"));
                });
                break;
            case "mkworld":
                // mkworld <nombre>: crea un mundo coop sin abrirlo
                HKMultiplayer.Game.World.WorldStore.Create(string.Join(" ", args.Skip(1)));
                break;
            case "worldcopy":
                // worldcopy send: el host envía ya la copia del mundo a todos los invitados (sin esperar los 2 minutos)
                // worldcopy status: cada mundo de este PC con su identificador, revisión, dueño (resumen corto) y de quién es copia
                if (args.Length > 1 && args[1] == "send") {
                    runner.World.ForceCopyNow();
                    Log.Info($"{Tag}worldcopy: envío forzado");
                } else {
                    Log.Info($"{Tag}worldcopy última fusión: {HKMultiplayer.Game.World.WorldSync.LastMergeSummary}");
                    foreach (var copyWorld in HKMultiplayer.Game.World.WorldStore.List()) {
                        Log.Info($"{Tag}worldcopy {copyWorld.Id}: uid={copyWorld.Uid ?? "-"} revision={copyWorld.Revision} " +
                                 $"clock={string.Join(",", HKMultiplayer.Game.World.WorldClock.Copy(copyWorld.Clock).Select(c => c.Key.Substring(0, 6) + ":" + c.Value))} " +
                                 $"owner={(copyWorld.OwnerKeyHash == null ? "-" : copyWorld.OwnerKeyHash.Substring(0, 6))} " +
                                 $"ownerName={copyWorld.OwnerName ?? "-"} copyFrom={copyWorld.CopyFrom ?? "-"} " +
                                 $"players={HKMultiplayer.Game.World.WorldStore.CharacterCount(copyWorld.Id)} " +
                                 $"playTime={(int) copyWorld.PlayTime}");
                    }
                }

                break;
            case "pdadd":
                // pdadd <campo> <cantidad>: suma a un número de la partida como el juego (IntAdd, sobre el valor de ahora)
                PlayerData.instance.IntAdd(args[1], int.Parse(args[2]));
                Log.Info($"{Tag}pd {args[1]}={PlayerData.instance.GetInt(args[1])}");
                break;
            case "givegeo":
                // givegeo <id del jugador> <cantidad>: regala geo como desde el panel de compañeros
                Log.Info($"{Tag}regalo: {runner.Actions.TryGiftGeo(ushort.Parse(args[1]), int.Parse(args[2])) ?? "enviado"}");
                break;
            case "uiselect":
                // uiselect <nombre>: resalta en el menú el primer objeto activo con ese nombre (como llegar a él con el mando)
                var uiName = string.Join(" ", args.Skip(1));
                var uiTarget = HKMultiplayer.Util.Compat.FindObjectsByType<UnityEngine.UI.Selectable>(FindObjectsSortMode.None)
                    .FirstOrDefault(sel => sel.gameObject.activeInHierarchy && sel.name == uiName);
                if (uiTarget == null) {
                    Log.Warn($"{Tag}no hay '{uiName}' en el menú");
                } else {
                    uiTarget.Select();
                    Log.Info($"{Tag}resaltado {PathOf(uiTarget.transform)}");
                }

                break;
            case "uimove":
                // uimove <up|down|left|right>: mueve lo resaltado como el mando (evento de mover de la interfaz)
                var moveTarget = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
                if (moveTarget != null) {
                    var axis = new UnityEngine.EventSystems.AxisEventData(UnityEngine.EventSystems.EventSystem.current) {
                        moveDir = args[1] switch {
                            "up" => UnityEngine.EventSystems.MoveDirection.Up,
                            "down" => UnityEngine.EventSystems.MoveDirection.Down,
                            "left" => UnityEngine.EventSystems.MoveDirection.Left,
                            _ => UnityEngine.EventSystems.MoveDirection.Right
                        }
                    };
                    UnityEngine.EventSystems.ExecuteEvents.Execute(moveTarget, axis, UnityEngine.EventSystems.ExecuteEvents.moveHandler);
                }

                break;
            case "uisubmit":
                // uisubmit: «aceptar» sobre lo resaltado, como el botón del mando
                var submitTarget = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
                if (submitTarget != null) {
                    Log.Info($"{Tag}aceptar en {PathOf(submitTarget.transform)}");
                    UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(submitTarget,
                        new UnityEngine.EventSystems.BaseEventData(UnityEngine.EventSystems.EventSystem.current),
                        UnityEngine.EventSystems.ExecuteEvents.submitHandler);
                }

                break;
            case "uicancel":
                // uicancel: Atrás/Cancelar sobre lo resaltado, como el botón del mando
                var cancelTarget = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
                if (cancelTarget != null) {
                    UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(cancelTarget,
                        new UnityEngine.EventSystems.BaseEventData(UnityEngine.EventSystems.EventSystem.current),
                        UnityEngine.EventSystems.ExecuteEvents.cancelHandler);
                }

                break;
            case "selected":
                // selected: lo resaltado en el menú (como lo movería el mando) y si se puede usar
                var selectedObject = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
                var selectable = selectedObject != null ? selectedObject.GetComponent<UnityEngine.UI.Selectable>() : null;
                Log.Info($"{Tag}resaltado {(selectedObject != null ? PathOf(selectedObject.transform) : "nada")} " +
                         $"tipo={selectable?.GetType().Name ?? "-"} usable={selectable != null && selectable.IsInteractable()} " +
                         $"arriba={selectable?.FindSelectableOnUp()?.name ?? "-"} abajo={selectable?.FindSelectableOnDown()?.name ?? "-"} " +
                         $"navegación={selectable?.navigation.mode.ToString() ?? "-"} seleccionables={UnityEngine.UI.Selectable.allSelectableCount}");
                break;
            case "fsmstates":
                // fsmstates <texto>: cada objeto de la sala cuyo nombre lo contiene, con su ruta y el estado de cada FSM (sin
                // límite, ordenados por ruta)
                var stateLines = new List<string>();
                var stateText = string.Join(" ", args.Skip(1));
                foreach (var fsm in HKMultiplayer.Util.Compat.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                    if (fsm.gameObject.scene.buildIndex < 0 ||
                        fsm.gameObject.name.IndexOf(stateText, StringComparison.OrdinalIgnoreCase) < 0) {
                        continue;
                    }

                    stateLines.Add($"{PathOf(fsm.transform)} [{fsm.FsmName}:{fsm.ActiveStateName}]" +
                                   (fsm.gameObject.activeInHierarchy ? string.Empty : " (inactivo)"));
                }

                stateLines.Sort(StringComparer.Ordinal);
                foreach (var line in stateLines) {
                    Log.Info($"{Tag}fsmstate {line}");
                }

                break;
            case "towall":
                // towall: busca una pared alta cerca (que siga 4 unidades más abajo), pega el caballero a ella en el aire y
                // pulsa hacia ella 1,5 s, para deslizarse por la pared
                var wallFound = false;
                for (var up = 3f; up <= 12f && !wallFound; up += 1f) {
                    var wallFrom = (Vector2) hero.transform.position + Vector2.up * up;
                    foreach (var dir in new[] { Vector2.left, Vector2.right }) {
                        var top = Physics2D.Raycast(wallFrom, dir, 15f, 1 << 8);
                        var low = Physics2D.Raycast(wallFrom + Vector2.down * 4f, dir, 15f, 1 << 8);
                        if (top.collider == null || low.collider == null || Mathf.Abs(top.point.x - low.point.x) > 0.3f) {
                            continue;
                        }

                        var leftWall = dir.x < 0f;
                        hero.transform.position = new Vector3(top.point.x + (leftWall ? 0.45f : -0.45f), wallFrom.y,
                            hero.transform.position.z);
                        InputSimulator.Press(leftWall ? "left" : "right", 1.5f);
                        Log.Info($"{Tag}pared a la {(leftWall ? "izquierda" : "derecha")} en x={top.point.x:0.00}");
                        wallFound = true;
                        break;
                    }
                }

                if (!wallFound) {
                    Log.Warn($"{Tag}no hay pared alta cerca");
                }

                break;
            case "pdset":
                // pdset <campo> <true|false|entero|decimal|texto>: cambia un dato de la partida como lo haría el juego
                if (typeof(PlayerData).GetField(args[1])?.FieldType == typeof(float)) {
                    PlayerData.instance.SetFloat(args[1], ParseFloat(args[2]));
                } else if (bool.TryParse(args[2], out var boolValue)) {
                    PlayerData.instance.SetBool(args[1], boolValue);
                } else if (int.TryParse(args[2], out var intValue)) {
                    PlayerData.instance.SetInt(args[1], intValue);
                } else {
                    PlayerData.instance.SetString(args[1], args[2]);
                }

                break;
            case "pdget":
                var pdValue = typeof(PlayerData).GetField(args[1])?.GetValue(PlayerData.instance);
                if (pdValue is System.Collections.Generic.List<string> pdList) {
                    // Las listas, con sus elementos (o si tiene uno: pdget <campo> <elemento>)
                    Log.Info(args.Length > 2
                        ? $"{Tag}pd {args[1]} tiene {args[2]}={pdList.Contains(args[2])} ({pdList.Count})"
                        : $"{Tag}pd {args[1]}={pdList.Count}: {string.Join(", ", pdList)}");
                } else if (pdValue != null && !pdValue.GetType().IsPrimitive && pdValue is not string && pdValue is not Enum &&
                           pdValue.GetType().Namespace != "UnityEngine") {
                    Log.Info($"{Tag}pd {args[1]}={Newtonsoft.Json.JsonConvert.SerializeObject(pdValue)}");
                } else {
                    Log.Info($"{Tag}pd {args[1]}={pdValue}");
                }

                break;
            case "pdjson":
                // pdjson <campo> <json>: pone un dato de la partida que es una estructura (estatuas, puertas de los Panteones)
                var jsonField = typeof(PlayerData).GetField(args[1]);
                jsonField?.SetValue(PlayerData.instance,
                    Newtonsoft.Json.JsonConvert.DeserializeObject(string.Join(" ", args.Skip(2)), jsonField.FieldType));
                Log.Info($"{Tag}pd {args[1]}={Newtonsoft.Json.JsonConvert.SerializeObject(jsonField?.GetValue(PlayerData.instance))}");
                break;
            case "pantheonbegin":
                // pantheonbegin: pulsa "empezar" en el cuadro abierto de la puerta de un Panteón (antes, up junto a ella)
                var challengeUi = HKMultiplayer.Util.Compat.FindObjectsByType<BossDoorChallengeUI>(FindObjectsSortMode.None).FirstOrDefault();
                if (challengeUi == null) {
                    Log.Warn($"{Tag}no hay cuadro de Panteón abierto");
                } else {
                    challengeUi.Begin();
                    Log.Info($"{Tag}Panteón empezado");
                }

                break;
            case "field":
                // field <objeto>|<componente>|<campo>: valor de un campo de un componente de cada objeto con ese nombre (p. ej.
                // el dato que mira un DeactivateIfPlayerdataTrue)
                var fieldArgs = string.Join(" ", args.Skip(1)).Split('|');
                foreach (var holder in Resources.FindObjectsOfTypeAll<Component>()
                             .Where(c => c.gameObject.scene.IsValid() && c.gameObject.name == fieldArgs[0] &&
                                         c.GetType().Name == fieldArgs[1])) {
                    var info = holder.GetType().GetField(fieldArgs[2],
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    Log.Info($"{Tag}campo {holder.gameObject.name}/{fieldArgs[1]}.{fieldArgs[2]}={info?.GetValue(holder)} " +
                             $"activo={holder.gameObject.activeInHierarchy}");
                }

                break;
            case "unlockset":
                // unlockset <clave> <entero>: cambia un desbloqueo del menú (p. ej. RecPermadeathMode) solo en los datos nuevos
                // del juego, sin tocar los antiguos
                var sharedData = Platform.Current.SharedData;
                var newShared = sharedData.GetType().GetField("newSharedData",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(sharedData) as Platform.ISharedData;
                newShared?.SetInt(args[1], int.Parse(args[2]));
                Log.Info($"{Tag}desbloqueo {args[1]}={GameManager.instance.GetStatusRecordInt(args[1])}");
                break;
            case "pantheonindex":
                // pantheonindex <n>: pone el jefe por el que va la secuencia del Panteón (con el último, al vencer al de
                // ahora se pasa al final)
                typeof(BossSequenceController).GetField("bossIndex",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.SetValue(null, int.Parse(args[1]));
                Log.Info($"{Tag}Panteón en el jefe {args[1]}");
                break;
            case "anykey":
                // anykey: como pulsar cualquier botón en la pantalla de resultados de un Panteón (lee el mando y el
                // teclado directamente, no los botones del caballero)
                var waitingField = typeof(BossDoorChallengeCompleteUI).GetField("waitingForInput",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                foreach (var completeUi in HKMultiplayer.Util.Compat.FindObjectsByType<BossDoorChallengeCompleteUI>(FindObjectsSortMode.None)) {
                    waitingField?.SetValue(completeUi, false);
                    Log.Info($"{Tag}resultados del Panteón cerrados");
                }

                break;
            case "pantheonstart":
                // pantheonstart <puerta>: empieza el Panteón de esa puerta del Atrio como su botón de empezar (avisa a la sala)
                Log.Info($"{Tag}Panteón: {(runner.Pantheons.TestStart(string.Join(" ", args.Skip(1))) ? "empezado" : "no hay esa puerta")}");
                break;
            case "rematch":
                // rematch: pulsa «Repetir jefe» como el botón de la pausa (si no se puede, el registro dice por qué)
                Log.Info($"{Tag}repetir jefe: {runner.BossReplay.Press() ?? "empezado"}");
                break;
            case "rematchleave":
                // rematchleave: pulsa «Salir de la revancha» como el botón de la pausa
                Log.Info($"{Tag}salir de la revancha: {runner.BossReplay.Leave() ?? "empezado"}");
                break;
            case "rematchinfo":
                // rematchinfo: si «Repetir jefe» aplica en esta sala, la fila de la tabla y la puerta de vuelta elegida
                Log.Info($"{Tag}repetir jefe: {runner.BossReplay.Describe()}");
                break;
            case "bossseq":
                // bossseq si|no: hace como si se estuviera dentro de un Panteón (IsInSequence), para ver lo que no
                // debe pasar entonces; no carga ningún jefe
                var seqType = typeof(BossSequenceController);
                var seqFlags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
                var seqOn = args.Length < 2 || args[1] != "no";
                seqType.GetField("currentData", seqFlags)?.SetValue(null,
                    seqOn ? Activator.CreateInstance(seqType.GetNestedType("BossSequenceData", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)) : null);
                seqType.GetField("currentSequence", seqFlags)?.SetValue(null,
                    seqOn ? ScriptableObject.CreateInstance<BossSequence>() : null);
                Log.Info($"{Tag}en un Panteón={BossSequenceController.IsInSequence}");
                break;
            case "sdset":
                // sdset <sala> <id>: marca un objeto de sala como activado (como al romper una pared)
                SceneData.instance.SaveMyState(new PersistentBoolData {
                    sceneName = args[1], id = string.Join(" ", args.Skip(2)), activated = true
                });
                break;
            case "sdclear":
                // sdclear <sala> <id>: vuelve a dejar sin activar un objeto de sala (p. ej. revivir un jefe)
                var cleared = SceneData.instance.FindMyState(new PersistentBoolData {
                    sceneName = args[1], id = string.Join(" ", args.Skip(2))
                });
                if (cleared != null) {
                    cleared.activated = false;
                }

                Log.Info($"{Tag}sd {args[1]}/{string.Join(" ", args.Skip(2))} sin activar: {(cleared != null ? "sí" : "no existía")}");
                break;
            case "sdlist":
                // sdlist <sala>: lo guardado de esa sala (objetos activados, números, piedras)
                foreach (var item in SceneData.instance.persistentBoolItems.Where(i => i.sceneName == args[1])) {
                    Log.Info($"{Tag}sd bool {item.id}={item.activated}{(item.semiPersistent ? " (semipersistente)" : string.Empty)}");
                }

                foreach (var item in SceneData.instance.persistentIntItems.Where(i => i.sceneName == args[1])) {
                    Log.Info($"{Tag}sd int {item.id}={item.value}{(item.semiPersistent ? " (semipersistente)" : string.Empty)}");
                }

                break;
            case "sdget":
                var stored = SceneData.instance.FindMyState(new PersistentBoolData { sceneName = args[1], id = args[2] });
                Log.Info($"{Tag}sd {args[1]}/{args[2]}={(stored == null ? "ninguno" : stored.activated.ToString())}");
                break;
            case "objs":
                // Objetos de la sala que se sincronizan en directo
                foreach (var line in runner.SceneObjects.Describe()) {
                    Log.Info($"{Tag}obj {line}");
                }

                break;
            case "extras":
                foreach (var line in runner.SceneObjects.DescribeExtras()) {
                    Log.Info($"{Tag}extra {line}");
                }

                break;
            case "hitrock":
                // hitrock <inicio del id>: golpea una piedra de geo
                if (!runner.SceneObjects.TestHitRock(string.Join(" ", args.Skip(1)))) {
                    Log.Warn($"{Tag}no hay piedra sin romper '{string.Join(" ", args.Skip(1))}'");
                }

                break;
            case "dropstalactite":
                if (!runner.SceneObjects.TestDropStalactite()) {
                    Log.Warn($"{Tag}no hay estalactitas sin caer en la sala");
                }

                break;
            case "movers":
                foreach (var line in runner.MovingObjects.Describe()) {
                    Log.Info($"{Tag}movil {line}");
                }

                break;
            case "moving":
                // moving <segundos>: objetos sólidos de la sala que se mueven o giran solos (plataformas, sierras...)
                StartCoroutine(FindMoving(ParseFloat(args[1])));
                break;
            case "wake":
                // wake <inicio del nombre>: enciende el primer enemigo apagado con ese nombre (los de las jaulas del
                // Coliseo) y lo pone junto al caballero
                var sleeping = HKMultiplayer.Util.Compat.FindObjectsByType<HealthManager>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .FirstOrDefault(h => !h.gameObject.activeInHierarchy && !h.isDead &&
                                         h.name.StartsWith(string.Join(" ", args.Skip(1)), StringComparison.Ordinal));
                if (sleeping == null) {
                    Log.Warn($"{Tag}no hay enemigo apagado '{string.Join(" ", args.Skip(1))}'");
                } else {
                    sleeping.transform.position = hero.transform.position + new Vector3(4f, 2f, 0f);
                    sleeping.gameObject.SetActive(true);
                    Log.Info($"{Tag}encendido {sleeping.name}");
                }

                break;
            case "hazards":
                // hazards: peligros animados que se alinean con el dueño de la sala
                Log.Info($"{Tag}{runner.Hazards.Describe()}");
                break;
            case "healthlist":
                // healthlist: todos los objetos con vida de la sala, con su padre y su huella (para ver repetidos)
                foreach (var hm in HKMultiplayer.Util.Compat.FindObjectsByType<HealthManager>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                    var t = hm.transform;
                    var hmFlags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    Log.Info($"{Tag}vida {hm.name} padre={(t.parent != null ? t.parent.name : "-")} " +
                             $"activo={hm.gameObject.activeInHierarchy} hermano={t.GetSiblingIndex()} " +
                             $"huella={HKMultiplayer.Game.Scene.ScenePaths.Hash(t):x8} hp={hm.hp} " +
                             $"jefe={HKMultiplayer.Game.Features.Difficulty.IsBoss(hm)} " +
                             $"escalaGG={typeof(HealthManager).GetField("hpScale", hmFlags)?.GetValue(hm) as UnityEngine.Object != null} " +
                             $"buscadioses={typeof(HealthManager).GetField("showGodfinderIcon", hmFlags)?.GetValue(hm)}");
                }

                break;
            case "arenas":
                // arenas: objetos que no son enemigos pero les dan órdenes o los encienden (controladores de combate).
                // Marcas: O=órdenes a enemigos, A=enciende enemigos, R=decide al azar, H=reacciona al caballero local
                // (zona o botón), T=a todos. Los que ya siguen a un controlador salen con *
                foreach (var line in DescribeArenas()) {
                    Log.Info($"{Tag}arena {line}");
                }

                break;
            case "fsmevent":
                // fsmevent <inicio del nombre>|<evento>: orden a un objeto móvil como desde su palanca o botón
                var eventArgs = string.Join(" ", args.Skip(1)).Split('|');
                if (!runner.MovingObjects.TestSendEvent(eventArgs[0], eventArgs[1])) {
                    Log.Warn($"{Tag}no hay objeto móvil '{eventArgs[0]}'");
                }

                break;
            case "fsmgo":
                // fsmgo <inicio del nombre>[/<fsm>]|<estado>: como fsmevent, pero pone ese estado (saltar oleadas del Coliseo)
                var goArgs = string.Join(" ", args.Skip(1)).Split('|');
                if (!runner.MovingObjects.TestSetState(goArgs[0], goArgs[1])) {
                    Log.Warn($"{Tag}no hay objeto móvil '{goArgs[0]}'");
                }

                break;
            case "fsmstate":
                // fsmstate <objeto>|<estado>[|<fsm>]: pone la FSM del objeto (la primera, o la de ese nombre) en ese estado
                // (p. ej. el golpe de una palanca)
                var fsmArgs = string.Join(" ", args.Skip(1)).Split('|');
                var fsmObject = GameObject.Find(fsmArgs[0]);
                var targetFsm = fsmObject == null ? null
                    : fsmArgs.Length > 2 ? fsmObject.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == fsmArgs[2])
                    : fsmObject.GetComponent<PlayMakerFSM>();
                if (targetFsm == null) {
                    Log.Warn($"{Tag}no existe '{fsmArgs[0]}'");
                } else {
                    targetFsm.SetState(fsmArgs[1]);
                }

                break;
            case "hitnearest":
                // hitnearest <objeto>[|evento]: el objeto con ese nombre más cercano al caballero recibe el evento (por
                // defecto NAIL HIT), como si lo golpeara de verdad
                var hitArgs = string.Join(" ", args.Skip(1)).Split('|');
                var hitEvent = hitArgs.Length > 1 ? hitArgs[1] : "NAIL HIT";
                var nearest = HKMultiplayer.Util.Compat.FindObjectsByType<PlayMakerFSM>(FindObjectsSortMode.None)
                    .Where(f => f.gameObject.name == hitArgs[0])
                    .OrderBy(f => (f.transform.position - hero.transform.position).sqrMagnitude)
                    .FirstOrDefault();
                if (nearest == null) {
                    Log.Warn($"{Tag}no existe '{hitArgs[0]}'");
                } else {
                    // A todas las FSM del objeto (los jefes tienen varias; cada una atiende sus eventos)
                    foreach (var hitFsm in nearest.GetComponents<PlayMakerFSM>()) {
                        Log.Info($"{Tag}{hitEvent} a {hitFsm.gameObject.name}/{hitFsm.FsmName} en {hitFsm.ActiveStateName}");
                        hitFsm.SendEvent(hitEvent);
                    }
                }

                break;
            case "killobj":
                // killobj <objeto>: muere por la vía normal del juego (HealthManager.Die), como de un aguijonazo
                var killTarget = GameObject.Find(string.Join(" ", args.Skip(1)));
                var killHealth = killTarget != null ? killTarget.GetComponent<HealthManager>() : null;
                if (killHealth == null) {
                    Log.Warn($"{Tag}no existe '{string.Join(" ", args.Skip(1))}' con HealthManager");
                } else {
                    killHealth.Die(null, AttackTypes.Nail, true);
                }

                break;
            case "findobj":
                // findobj <texto>: objetos de la sala cuyo nombre lo contiene, con sus componentes
                var needle = string.Join(" ", args.Skip(1));
                var shown = 0;
                foreach (var found in HKMultiplayer.Util.Compat.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                    if (found.name.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0 || shown++ >= 15) {
                        continue;
                    }

                    var components = string.Join(",", found.GetComponents<Component>().Select(c => c.GetType().Name));
                    var fsms = string.Join(",", found.GetComponents<PlayMakerFSM>().Select(f => f.FsmName + ":" + f.ActiveStateName));
                    Log.Info($"{Tag}obj {found.name} padre={(found.parent != null ? found.parent.name : "-")}{(found.gameObject.activeInHierarchy ? "" : " (inactivo)")} [{components}] fsm=[{fsms}] " +
                             $"pos=({found.position.x:0.0},{found.position.y:0.0})" +
                             (found.GetComponent<Collider2D>() is { } box ? $" caja={box.bounds.min:F1}-{box.bounds.max:F1}" : string.Empty));
                }

                break;
            case "findactive":
                // findactive <texto>: solo los objetos activos cuyo nombre lo contiene, con su posición
                var activeNeedle = string.Join(" ", args.Skip(1));
                foreach (var found in HKMultiplayer.Util.Compat.FindObjectsByType<Transform>(FindObjectsSortMode.None)) {
                    if (found.name.IndexOf(activeNeedle, StringComparison.OrdinalIgnoreCase) >= 0) {
                        var fsms = string.Join(",", found.GetComponents<PlayMakerFSM>().Select(f => f.FsmName + ":" + f.ActiveStateName));
                        Log.Info($"{Tag}activo {found.name} padre={(found.parent != null ? found.parent.name : "-")} " +
                                 $"pos=({found.position.x:0.0},{found.position.y:0.0}) fsm=[{fsms}]");
                    }
                }

                break;
            case "methods":
                // methods <tipo>: métodos y campos de un tipo del juego (para saber cómo engancharse a él)
                var type = typeof(HeroController).Assembly.GetType(args[1]);
                if (type == null) {
                    Log.Warn($"{Tag}no existe el tipo '{args[1]}'");
                    break;
                }

                const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
                foreach (var method in type.GetMethods(all)) {
                    Log.Info($"{Tag}método {method.ReturnType.Name} {method.Name}({string.Join(", ", method.GetParameters().Select(x => x.ParameterType.Name))})");
                }

                foreach (var field in type.GetFields(all)) {
                    Log.Info($"{Tag}campo {field.FieldType.Name} {field.Name}");
                }

                break;
            case "fsmnames":
                // Nombres de FSM de la sala y cuántas hay de cada uno
                foreach (var group in HKMultiplayer.Util.Compat.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                             .GroupBy(f => f.FsmName).OrderByDescending(g => g.Count())) {
                    Log.Info($"{Tag}fsmname {group.Key} x{group.Count()} ej={group.First().gameObject.name}");
                }

                break;
            case "tpobj":
                // tpobj <objeto> [altura]: el caballero aparece encima del objeto
                var tpArgs = string.Join(" ", args.Skip(1)).Split('|');
                var tpTarget = GameObject.Find(tpArgs[0]);
                if (tpTarget == null) {
                    Log.Warn($"{Tag}no existe '{tpArgs[0]}'");
                } else {
                    var above = tpArgs.Length > 1 ? ParseFloat(tpArgs[1]) : 1.5f;
                    var p = tpTarget.transform.position;
                    hero.transform.position = new Vector3(p.x, p.y + above, hero.transform.position.z);
                }

                break;
            case "notice":
                // notice <texto>: aviso normal del mod (abajo a la derecha); | separa líneas
                HKMultiplayer.UI.Notice.Show(string.Join(" ", args.Skip(1)).Replace("|", System.Environment.NewLine), 10f);
                break;
            case "say":
                // say <segundos> <texto>: cartel grande arriba; | separa líneas
                HKMultiplayer.UI.Banner.Show(string.Join(" ", args.Skip(2)).Replace('|', '\n'), ParseFloat(args[1]));
                break;
            case "breakables":
                Log.Info($"{Tag}rompibles: {runner.Breakables.Count} en la sala, {runner.Breakables.BrokenCount()} rotos");
                break;
            case "breaklist":
                // breaklist: cada rompible de la sala con su tipo, id, estado y posición
                foreach (var line in runner.Breakables.Describe()) {
                    Log.Info($"{Tag}rompible {line}");
                }

                break;
            case "breakname":
                // breakname <texto>: rompe los rompibles enteros cuyo nombre lo contiene
                Log.Info($"{Tag}rotos {runner.Breakables.TestBreakNamed(string.Join(" ", args.Skip(1)))}");
                break;
            case "breaknear":
                // breaknear <cantidad>: rompe los rompibles enteros más cercanos al jugador
                Log.Info($"{Tag}rotos {runner.Breakables.TestBreakNearest(int.Parse(args[1]))}");
                break;
            case "gates":
                foreach (var gate in HKMultiplayer.Util.Compat.FindObjectsByType<TransitionPoint>(FindObjectsSortMode.None)) {
                    Log.Info($"{Tag}puerta {gate.name} pos=({gate.transform.position.x:0.0},{gate.transform.position.y:0.0})");
                }

                break;
            case "activate":
                // activate <inicio del id>: activa un objeto de la sala como si lo hubiera hecho este jugador
                if (!runner.SceneObjects.TestActivate(string.Join(" ", args.Skip(1)))) {
                    Log.Warn($"{Tag}no hay objeto sin activar '{string.Join(" ", args.Skip(1))}'");
                }

                break;
            case "enemies":
                foreach (var line in runner.Enemies.Describe()) {
                    Log.Info($"{Tag}enemigo {line}");
                }

                break;
            case "climbers":
                // climbers: los que andan por paredes y techos (posición, giro, velocidad y si tienen suelo)
                foreach (var line in runner.Enemies.DescribeClimbers()) {
                    Log.Info($"{Tag}climber {line}");
                }

                break;
            case "abilities":
                // abilities: las habilidades propias y las de cada compañero (bits) que cuentan para cargar partes de sala
                Log.Info($"{Tag}habilidades {runner.PartyAbilities.Describe()}");
                Log.Info($"{Tag}objetos compartidos {runner.SharedItems.Describe()}");
                break;
            case "whynot":
                // whynot <nombre>: por qué el mod sigue o no a ese enemigo (los filtros del repaso de la sala)
                foreach (var line in runner.Enemies.ExplainTracking(string.Join(" ", args.Skip(1)))) {
                    Log.Info($"{Tag}seguir {line}");
                }

                break;
            case "lastgate":
                // lastgate <puerta>: como si se acabara de cruzar esa puerta (TransitionPoint.lastEntered). Algunas partes
                // de sala solo se cargan si se llega por cierta puerta caminando (los Caballeros Vigilantes, desde abajo)
                TransitionPoint.lastEntered = args[1];
                break;
            case "menufake":
                // menufake <n>: dibuja n jugadores de más en el menú Multijugador de la pausa (lista y compañeros), para ver
                // cómo queda con la partida llena; 0 los quita
                HKMultiplayer.UI.SessionMenu.TestExtraPlayers = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 0;
                Log.Info($"{Tag}menufake {HKMultiplayer.UI.SessionMenu.TestExtraPlayers}");
                break;
            case "hudfake":
                // hudfake <n>: n compañeros de más solo en el panel de la esquina (vida variada, el tercero en otra zona); 0 los quita
                HKMultiplayer.Game.Features.PartnerHud.TestExtraPartners =
                    args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 0;
                Log.Info($"{Tag}hudfake {HKMultiplayer.Game.Features.PartnerHud.TestExtraPartners}: {runner.Hud.DescribeShown()}");
                break;
            case "hudfakehp":
                // hudfakehp <i> <vida>: cambia la vida del ficticio i (1..n)
                var hudHpOk = HKMultiplayer.Game.Features.PartnerHud.TestSetFakeHealth(
                    int.Parse(args[1], CultureInfo.InvariantCulture), int.Parse(args[2], CultureInfo.InvariantCulture));
                Log.Info($"{Tag}hudfakehp {args[1]} {args[2]}: {(hudHpOk ? "ok" : "no existe")}");
                break;
            case "hudfakedown":
                // hudfakedown <i> <0|1>: lo pone caído (1) o en pie (0)
                var hudDownOk = HKMultiplayer.Game.Features.PartnerHud.TestSetFakeDowned(
                    int.Parse(args[1], CultureInfo.InvariantCulture), args[2] == "1");
                Log.Info($"{Tag}hudfakedown {args[1]} {args[2]}: {(hudDownOk ? "ok" : "no existe")}");
                break;
            case "hudshown":
                // hudshown: los compañeros que muestra ahora el panel, en orden, y el texto de «+N»
                Log.Info($"{Tag}hudshown {runner.Hud.DescribeShown()}");
                break;
            case "expnotice":
                // expnotice <n>: el aviso de partida con más de 4 jugadores, como si acabara de entrar el número n
                MultiplayerRunner.ShowExperimentalNotice(args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 5);
                Log.Info($"{Tag}expnotice");
                break;
            case "duel":
                // duel [id|decline]: pulsa el botón del duelo de ese compañero (retar, aceptar o terminar), rechaza el reto
                // pendiente o, sin nada, solo describe el duelo
                var duelArg = args.Length > 1 ? args[1] : string.Empty;
                var duelResult = duelArg == "decline" ? runner.Duel.DeclineInvite()
                    : ushort.TryParse(duelArg, out var duelPartner) ? runner.Duel.Press(duelPartner)
                    : null;
                Log.Info($"{Tag}duel {duelArg} {duelResult ?? "ok"} {runner.Duel.Describe()}");
                break;
            case "colors":
                // colors <color|normal> [tono -2..2]: color propio de la capa (p. ej. green -1)
                HKMultiplayer.Game.Features.KnightColors.SetLocal(new HKMultiplayer.Settings.KnightColor {
                    Name = args.Length > 1 && args[1] != "normal" ? args[1] : string.Empty,
                    Shade = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 0
                });
                Log.Info($"{Tag}colors {runner.Colors.Describe()}");
                break;
            case "texdump":
                // texdump <colección> [x y ancho alto] [colored]: guarda la textura de una colección de sprites (p. ej. Knight;
                // espacios del nombre con _) en PNG junto al registro, o solo ese trozo, y en el registro sus colores más
                // frecuentes (opacos, redondeados a 16 niveles por canal). Con colored, con los colores propios
                var crop = args.Length >= 6 ? args.Skip(2).Take(4).Select(a => int.Parse(a, CultureInfo.InvariantCulture)).ToArray() : null;
                TexDump(args.Length > 1 ? args[1].Replace('_', ' ') : "Knight", crop, args.Contains("colored") ? runner.Colors.Local : null);
                break;
            case "sceneshot":
                // sceneshot [list]: objetos de la sala que se ven o que chocan (suelos, paredes, ventanas, rejas) y si están
                // encendidos, con una huella del conjunto. Sin enemigos, sin copias del pool ni lo del mod. Con "list",
                // también cada uno
                var shot = SceneShot();
                Log.Info($"{Tag}sceneshot {shot.Count} hash={HKMultiplayer.Game.Scene.ScenePaths.Fnv(string.Join("|", shot)):x8}");
                if (args.Length > 1 && args[1] == "list") {
                    foreach (var line in shot) {
                        Log.Info($"{Tag}so {line}");
                    }
                }

                break;
            case "bossloaders":
                // bossloaders: las partes de la sala que se cargan con condiciones (la sala de un jefe: Ruins2_03_boss) y
                // de qué dependen: el dato del jugador, las pruebas extra y la puerta por la que hay que entrar
                foreach (var loader in HKMultiplayer.Util.Compat.FindObjectsByType<SceneAdditiveLoadConditional>(FindObjectsInactive.Include,
                             FindObjectsSortMode.None)) {
                    var bools = loader.extraBoolTests == null ? "-"
                        : string.Join(",", loader.extraBoolTests.Select(t => $"{t.playerDataBool}={t.value}"));
                    var ints = loader.extraIntTests == null ? "-"
                        : string.Join(",", loader.extraIntTests.Select(t =>
                            $"{t.playerDataInt} {t.testType} {(string.IsNullOrEmpty(t.otherPlayerDataInt) ? t.value.ToString() : t.otherPlayerDataInt)}"));
                    Log.Info($"{Tag}cargador {loader.name} carga={loader.sceneNameToLoad} alt={loader.altSceneNameToLoad} " +
                             $"necesita={loader.needsPlayerDataBool}={loader.playerDataBoolValue} " +
                             $"int={loader.needsPlayerDataInt}={loader.playerDataIntValue}({loader.isIntValue}) extra=[{bools}] " +
                             $"extraInt=[{ints}] puerta={loader.doorTrigger} persistente={loader.usePersistentBoolItem}" +
                             $"({loader.persistentBoolData?.sceneName}/{loader.persistentBoolData?.id})");
                }

                break;
            case "bosses":
                foreach (var line in runner.Enemies.DescribeBosses()) {
                    Log.Info($"{Tag}{line}");
                }

                break;
            case "netsim":
                // netsim <retraso ms> <variación ms> <pérdida %> [KB/s]: la próxima partida (host o unirse) va como una mala
                // conexión; con KB/s, la subida del otro extremo tiene ese límite y la cola de un router
                HKMultiplayer.Net.Transport.LaggyTransport.NextLatency = ParseFloat(args[1]) / 1000f;
                HKMultiplayer.Net.Transport.LaggyTransport.NextJitter = ParseFloat(args[2]) / 1000f;
                HKMultiplayer.Net.Transport.LaggyTransport.NextLoss = ParseFloat(args[3]) / 100f;
                HKMultiplayer.Net.Transport.LaggyTransport.NextRate = args.Length > 4 ? ParseFloat(args[4]) * 1024f : 0f;
                break;
            case "hitall":
                // hitall <daño> [real]: golpea a todos los enemigos vivos de la sala, como el caballero. Con "real" no hiere
                // a los invulnerables (como un aguijonazo de verdad); sin él, sí
                Log.Info($"{Tag}golpeados {runner.Enemies.TestHitAll(int.Parse(args[1]), !(args.Length > 2 && args[2] == "real"))}");
                break;
            case "parts":
                // parts <enemigo>: piezas que se mueven aparte de ese enemigo
                foreach (var line in runner.Enemies.DescribeParts(string.Join(" ", args.Skip(1)))) {
                    Log.Info($"{Tag}pieza {line}");
                }

                break;
            case "hitenemytype":
                // hitenemytype <tipo> <daño> <nombre>: golpe de ese tipo (Nail, Spell, Acid, Generic, SharpShadow...)
                if (!runner.Enemies.TestHit(string.Join(" ", args.Skip(3)), int.Parse(args[2]),
                        (AttackTypes) Enum.Parse(typeof(AttackTypes), args[1], true))) {
                    Log.Warn($"{Tag}no hay enemigo vivo '{string.Join(" ", args.Skip(3))}'");
                }

                break;
            case "hitid":
                // hitid <id> <daño>: golpe de aguijón de este jugador a ese enemigo (id en hexadecimal, como en la lista)
                if (!runner.Enemies.TestHitId(Convert.ToUInt32(args[1], 16), int.Parse(args[2]))) {
                    Log.Warn($"{Tag}no hay enemigo vivo con id {args[1]}");
                }

                break;
            case "hitenemy":
                // hitenemy <inicio del nombre> <daño>: golpe de aguijón de este jugador
                var enemyName = string.Join(" ", args.Skip(1).Take(args.Length - 2));
                if (!runner.Enemies.TestHit(enemyName, int.Parse(args[args.Length - 1]))) {
                    Log.Warn($"{Tag}no hay enemigo vivo '{enemyName}'");
                }

                break;
            case "enemytrace":
                // enemytrace <segundos> <inicio del nombre>: cada 0,1 s, con la hora del reloj (ms UTC), posición, si se ve,
                // estado de cada FSM y si es marioneta
                StartCoroutine(TraceEnemy(ParseFloat(args[1]), string.Join(" ", args.Skip(2))));
                break;
            case "respawnmarkers":
                // respawnmarkers: cada sitio seguro de la sala (HazardRespawnMarker): el suelo que elige el cuerpo del caído
                // (Revive.GroundBelow desde el marcador) y el que hay de verdad (rayo desde 3 unidades más arriba). "MAL" si
                // no coinciden (el cuerpo quedaría en otro suelo, p. ej. debajo)
                var groundBelow = typeof(HKMultiplayer.Game.Features.Revive).GetMethod("GroundBelow",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                Log.Info($"{Tag}rayos desde dentro de un colisionador: {Physics2D.queriesStartInColliders}");
                foreach (var marker in HKMultiplayer.Util.Compat.FindObjectsByType<HazardRespawnMarker>(FindObjectsSortMode.None)) {
                    var at = marker.transform.position;
                    var callArgs = new object[] { hero, at, null, 10f };
                    var found = groundBelow != null && (bool) groundBelow.Invoke(null, callArgs);
                    var bodyGround = found ? (Vector3) callArgs[2] : at;
                    var feet = hero.GetComponent<BoxCollider2D>() is { } heroBox
                        ? (heroBox.size.y * 0.5f - heroBox.offset.y) * Mathf.Abs(heroBox.transform.lossyScale.y) : 0f;
                    var truth = Physics2D.Raycast((Vector2) at + Vector2.up * 3f, Vector2.down, 13f, 1 << 8);
                    var realGround = truth.collider != null ? truth.point.y + feet + 0.01f : float.NaN;
                    var bad = found && truth.collider != null && Mathf.Abs(bodyGround.y - realGround) > 0.5f;
                    Log.Info($"{Tag}marcador {PathOf(marker.transform)} en ({at.x:0.00}, {at.y:0.00}): cuerpo " +
                             $"{(found ? bodyGround.y.ToString("0.00") : "sin suelo")} suelo real {realGround:0.00}{(bad ? " MAL" : "")}");
                }

                break;
            case "activator":
                // activator <nombre>: si el FSMActivator de ese objeto ya encendió sus FSM, y qué zonas activas (ActiveRegion)
                // lo tocan ahora
                var activatorObject = GameObject.Find(string.Join(" ", args.Skip(1)));
                var activator = activatorObject != null ? activatorObject.GetComponent<FSMActivator>() : null;
                if (activator == null) {
                    Log.Warn($"{Tag}sin FSMActivator en '{string.Join(" ", args.Skip(1))}'");
                    break;
                }

                var activatedField = typeof(FSMActivator).GetField("activated", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var touching = HKMultiplayer.Util.Compat.FindObjectsByType<ActiveRegion>(FindObjectsSortMode.None)
                    .Where(region => region.GetComponent<Collider2D>() != null && activatorObject.GetComponent<Collider2D>() != null &&
                                     region.GetComponent<Collider2D>().IsTouching(activatorObject.GetComponent<Collider2D>()))
                    .Select(region => PathOf(region.transform));
                var regions = HKMultiplayer.Util.Compat.FindObjectsByType<ActiveRegion>(FindObjectsSortMode.None)
                    .Select(region => $"{PathOf(region.transform)} activo={region.isActiveAndEnabled} cuerpo={region.GetComponent<Rigidbody2D>()?.bodyType.ToString() ?? "-"}");
                Log.Info($"{Tag}activator {activatorObject.name} activado={activatedField?.GetValue(activator)} " +
                         $"encendido={activator.enabled} tocan=[{string.Join(", ", touching)}] zonas=[{string.Join("; ", regions)}]");
                break;
            case "objtrace":
                // objtrace <segundos> <nombre>: como enemytrace, para cualquier objeto activo con ese nombre (la guadaña de
                // Galien): cada 0,1 s, con la hora del reloj (ms UTC), su posición y el estado de sus FSM
                StartCoroutine(TraceObject(ParseFloat(args[1]), string.Join(" ", args.Skip(2))));
                break;
            case "moveobj":
                // moveobj <ruta del objeto>|<x>|<y>: lleva ese objeto a ese punto (p. ej. un recorte de la oscuridad)
                var moveObjArgs = string.Join(" ", args.Skip(1)).Split('|');
                var movedObj = GameObject.Find(moveObjArgs[0]);
                if (movedObj == null) {
                    Log.Warn($"{Tag}no existe '{moveObjArgs[0]}'");
                } else {
                    movedObj.transform.position = new Vector3(ParseFloat(moveObjArgs[1]), ParseFloat(moveObjArgs[2]),
                        movedObj.transform.position.z);
                    Log.Info($"{Tag}{movedObj.name} llevado a {movedObj.transform.position}");
                }

                break;
            case "moveenemy":
                // moveenemy <inicio del nombre>|<x>|<y>: lleva ese enemigo (vivo y encendido) a ese punto, p. ej. bajo una liana
                var moveArgs = string.Join(" ", args.Skip(1)).Split('|');
                var moved = HKMultiplayer.Util.Compat.FindObjectsByType<HealthManager>(FindObjectsSortMode.None)
                    .FirstOrDefault(h => h.name.StartsWith(moveArgs[0]) && !h.GetIsDead());
                if (moved == null) {
                    Log.Warn($"{Tag}no hay ningún enemigo vivo '{moveArgs[0]}'");
                } else {
                    moved.transform.position = new Vector3(ParseFloat(moveArgs[1]), ParseFloat(moveArgs[2]), moved.transform.position.z);
                    Log.Info($"{Tag}{moved.name} llevado a {moved.transform.position}");
                }

                break;
            case "tpenemy":
                // tpenemy <inicio del nombre>: este jugador va junto a ese enemigo
                if (runner.Enemies.TryGetPosition(string.Join(" ", args.Skip(1)), out var enemyPosition)) {
                    hero.transform.position = new Vector3(enemyPosition.x - 3f, enemyPosition.y + 1f, hero.transform.position.z);
                }

                break;
            case "rest":
                // Como descansar en un banco (fija la reaparición donde ya estaba)
                var pd = PlayerData.instance;
                pd.SetBenchRespawn(pd.respawnMarkerName, pd.respawnScene, pd.respawnType, pd.respawnFacingRight);
                break;
            case "fsmdump":
                // fsmdump <nombre del objeto>: estados, acciones y transiciones de sus FSM
                var dumpTarget = GameObject.Find(string.Join(" ", args.Skip(1)));
                if (dumpTarget == null) {
                    Log.Warn($"{Tag}no existe '{string.Join(" ", args.Skip(1))}'");
                    break;
                }

                foreach (var fsm in dumpTarget.GetComponents<PlayMakerFSM>()) {
                    Log.Info($"{Tag}fsm '{fsm.FsmName}' inicio={fsm.Fsm.StartState} actual={fsm.ActiveStateName}");
                    foreach (var variable in fsm.FsmVariables.IntVariables) {
                        Log.Info($"{Tag}  int {variable.Name}={variable.Value}");
                    }

                    foreach (var variable in fsm.FsmVariables.BoolVariables) {
                        Log.Info($"{Tag}  bool {variable.Name}={variable.Value}");
                    }

                    var objectVariables = fsm.FsmVariables.GameObjectVariables;
                    for (var v = 0; v < objectVariables.Length; v++) {
                        var value = objectVariables[v].Value;
                        Log.Info($"{Tag}  objeto {v} {objectVariables[v].Name}={(value != null ? value.name : "-")}");
                    }

                    var globals = string.Join(", ", fsm.FsmGlobalTransitions.Select(tr => $"{tr.EventName}->{tr.ToState}"));
                    Log.Info($"{Tag}  globales: {globals}");

                    foreach (var state in fsm.FsmStates) {
                        var actions = string.Join(", ", state.Actions.Select(a => a.GetType().Name));
                        var transitions = string.Join(", ", state.Transitions.Select(tr => $"{tr.EventName}->{tr.ToState}"));
                        Log.Info($"{Tag}  [{state.Name}] {actions} | {transitions}");
                    }
                }

                break;
            case "fsmactions":
                // fsmactions <objeto>|<estado>: parámetros de cada acción de ese estado (qué variable o FSM tocan)
                var actionArgs = string.Join(" ", args.Skip(1)).Split('|');
                var actionObject = GameObject.Find(actionArgs[0]);
                if (actionObject == null) {
                    Log.Warn($"{Tag}no existe '{actionArgs[0]}'");
                    break;
                }

                // Con "*" como estado, todos los estados
                foreach (var fsm in actionObject.GetComponents<PlayMakerFSM>())
                foreach (var state in fsm.FsmStates.Where(s => actionArgs[1] == "*" || s.Name == actionArgs[1])) {
                    foreach (var action in state.Actions) {
                        var fields = action.GetType().GetFields(System.Reflection.BindingFlags.Public |
                                                                System.Reflection.BindingFlags.Instance)
                            .Select(f => $"{f.Name}={DescribeValue(f.GetValue(action))}");
                        Log.Info($"{Tag}  {fsm.FsmName}/{state.Name} {action.GetType().Name}: {string.Join(" ", fields)}");
                    }
                }

                break;
            case "leavegame":
                // Sale de la partida como desde la pausa (en el mundo del host: guarda y vuelve al menú)
                runner.LeaveFromGame();
                break;
            case "save":
                // Guarda como en un banco
                GameManager.instance.SaveGame();
                break;
            case "tomenu":
                StartCoroutine(GameManager.instance.ReturnToMainMenu(GameManager.ReturnToMainMenuSaveModes.SaveAndContinueOnFail));
                break;
            case "join":
                // join <dirección> <puerto> <código> <nombre>
                runner.Join(args[1], int.Parse(args[2]), args[3], args[4]);
                break;
            case "steamsim":
                // Usa la plataforma local con la cuenta indicada
                Steam.SteamLink.UseSimulated(int.Parse(args[1]));
                break;
            case "steamjoin":
                // steamjoin <n> <nombre>: se une por Steam a la sala de la cuenta n, como desde la lista de amigos
                runner.JoinSteamLobby(Steam.SimulatedSteamPlatform.LobbyOf(int.Parse(args[1])), args.Length > 2 ? args[2] : "Invitado");
                break;
            case "steamaccess":
                // steamaccess <0|1|2>: quién entra por Steam en las partidas que hostea (amigos, solo invitados, nadie)
                HKMultiplayerMod.Settings.SteamAccess = int.Parse(args[1]);
                break;
            case "steaminvite":
                // steaminvite <n>: invita a la cuenta n a la sala de esta, y la otra la acepta
                (Steam.SteamLink.Platform as Steam.SimulatedSteamPlatform)?.Invite(int.Parse(args[1]));
                break;
            case "steamfriends": {
                // Amigos de Steam con partida abierta, como los enseña el menú Multijugador
                var steam = Steam.SteamLink.Platform;
                Log.Info(Tag + (steam == null
                    ? "steam no"
                    : $"steam cuenta={steam.LocalId % 100} sala={(steam.Lobby == 0 ? "-" : (steam.Lobby % 100).ToString())} amigos=[" +
                      string.Join(", ", steam.FriendGames().Select(game => $"{game.Name}:{game.Lobby % 100}")) + "]"));
                break;
            }
            case "leave":
                runner.Leave();
                break;
            case "loadslot":
                GameManager.instance.LoadGameFromUI(int.Parse(args[1]));
                break;
            case "newgame":
                GameManager.instance.profileID = int.Parse(args[1]);
                GameManager.instance.StartNewGame(false, false);
                break;
            case "autoskip":
                // autoskip si|no: salta solas las cinemáticas en cuanto se pueden saltar (y el invitado nuevo no ve la
                // introducción del juego)
                AutoSkip = args.Length < 2 || args[1] != "no";
                Log.Info($"{Tag}autoskip={AutoSkip}");
                break;
            case "skip":
                var input = GameManager.instance.inputHandler;
                // Como el juego, solo dentro de una cinemática: fuera, la marca se quedaría puesta y no se podría saltar la siguiente
                if (GameManager.instance.gameState == GlobalEnums.GameState.CUTSCENE &&
                    input.skipMode is not (GlobalEnums.SkipPromptMode.NOT_SKIPPABLE
                        or GlobalEnums.SkipPromptMode.NOT_SKIPPABLE_DUE_TO_LOADING) && !input.skippingCutscene) {
                    input.skippingCutscene = true;
                    GameManager.instance.SkipCutscene();
                }

                break;
            case "fadein":
                // fadein: quita el negro de la pantalla como al acabar de entrar en una sala (al entrar con goscene por una
                // puerta de llegada de sueño, door_dreamEnter de Godhome, su fundido de entrada no se hace)
                GameManager.instance.FadeSceneIn();
                break;
            case "lastdoor":
                // lastdoor <puerta>: como si la última puerta cruzada fuera esa (la arena de los Caballeros Vigía solo se
                // carga al entrar por "top1"; goscene no cruza ninguna)
                TransitionPoint.lastEntered = args.Length > 1 ? args[1] : string.Empty;
                break;
            case "goscene":
                // goscene <sala> <puerta>: entra por esa puerta, como al cruzarla
                HKMultiplayer.Game.Features.ForcedTravelLeftovers.Mark();
                GameManager.instance.BeginSceneTransition(new GameManager.SceneLoadInfo {
                    SceneName = args[1],
                    EntryGateName = args[2],
                    EntryDelay = 0f,
                    PreventCameraFadeOut = false,
                    WaitForSceneTransitionCameraFade = true,
                    AlwaysUnloadUnusedAssets = false
                });
                break;
            case "die":
                // die: el caballero recibe un golpe mortal, como en el juego (muerte, sombra y vuelta al banco)
                PlayerData.instance.SetInt("health", 1);
                hero.TakeDamage(hero.gameObject, GlobalEnums.CollisionSide.top, 99, 1);
                break;
            case "god":
                // god [no]: los golpes al caballero se registran sin quitarle vida
                _god = args.Length < 2 || args[1] != "no";
                break;
            case "hurt":
                // hurt [daño] [tipo]: el caballero recibe un golpe (por defecto de 1, de enemigo); tipo 2 = pinchos, 3 = ácido
                hero.TakeDamage(hero.gameObject, GlobalEnums.CollisionSide.left, args.Length > 1 ? int.Parse(args[1]) : 1,
                    args.Length > 2 ? int.Parse(args[2]) : 1);
                break;
            case "tp":
                // tp <x> <y> [respawn]: con "respawn", si pisa pinchos vuelve aquí y no a la entrada de la sala. Solo en
                // un sitio seguro: sobre un suelo que luego se llena de pinchos (el Coliseo) reaparecería en ellos sin fin
                hero.transform.position = new Vector3(ParseFloat(args[1]), ParseFloat(args[2]), hero.transform.position.z);
                if (args.Length > 3 && args[3] == "respawn") {
                    hero.SetHazardRespawn(hero.transform.position, hero.cState.facingRight);
                }

                break;
            case "press":
                // press <botón> [segundos]: botones de HeroActions (left, right, up, down, jump, attack, dash...)
                if (!InputSimulator.Press(args[1], args.Length > 2 ? ParseFloat(args[2]) : 0.12f)) {
                    Log.Warn($"{Tag}no existe el botón '{args[1]}'");
                }

                break;
            case "speed":
                // speed <factor>: el juego va así de rápido (1 = normal); para pasar pruebas largas (el Coliseo de Oro)
                _speed = Mathf.Clamp(ParseFloat(args[1]), 0.1f, 4f);
                Time.timeScale = _speed;
                Log.Info($"{Tag}velocidad del juego: {_speed:0.##}×");
                break;
            case "pressin":
                // pressin <segundos> <botón> [segundos pulsado]: pulsa el botón pasado ese rato, medido en el juego y no entre
                // lecturas de órdenes (que van por tandas): el salto en el aire justo después de un tp
                StartCoroutine(PressIn(ParseFloat(args[1]), args[2], args.Length > 3 ? ParseFloat(args[3]) : 0.12f));
                break;
            case "pressat":
                // pressat <hora en ms desde 1970 (UTC)> <botón> [segundos]: pulsa el botón a esa hora del reloj del PC
                StartCoroutine(PressAt(long.Parse(args[1]), args[2], args.Length > 3 ? ParseFloat(args[3]) : 0.12f));
                break;
            case "slashes":
                // slashes <cuántos> <segundos entre uno y otro> [up|down]: ráfaga de aguijonazos seguidos, con arriba o
                // abajo pulsado
                StartCoroutine(Slashes(int.Parse(args[1]), ParseFloat(args[2]), args.Length > 3 ? args[3] : null));
                break;
            case "status":
                Log.Info(Tag + "status " + DescribeStatus());
                break;
            case "hero":
                // Por qué el caballero no responde: control, estados y pausa
                Log.Info($"{Tag}hero acceptingInput={hero.acceptingInput} controlReqlinquished={hero.controlReqlinquished} " +
                         $"dead={hero.cState.dead} transitioning={hero.cState.transitioning} hazardDeath={hero.cState.hazardDeath} " +
                         $"hazardRespawning={hero.cState.hazardRespawning} recoiling={hero.cState.recoiling} " +
                         $"invulnerable={hero.cState.invulnerable} focusing={hero.cState.focusing} " +
                         $"isPaused={GameManager.instance.isPaused} gameState={GameManager.instance.gameState} " +
                         $"timeScale={Time.timeScale} heroState={hero.hero_state} transitionState={hero.transitionState} " +
                         $"anim={hero.GetComponent<tk2dSpriteAnimator>()?.CurrentClip?.name}");
                break;
            case "regain":
                // Devuelve el control al caballero
                hero.RegainControl();
                hero.AcceptInput();
                hero.StartAnimationControl();
                break;
            case "shot":
                var path = Path.Combine(Application.persistentDataPath, args[1] + ".png");
                ScreenCapture.CaptureScreenshot(path);
                Log.Info($"{Tag}captura -> {path}");
                break;
            case "stagtravel":
                // stagtravel <sala> <número de estación>: como elegir ese destino en el ciervo de esta sala
                var stag = HKMultiplayer.Util.Compat.FindObjectsByType<PlayMakerFSM>(FindObjectsSortMode.None)
                    .FirstOrDefault(f => f.FsmName == "Stag Control");
                if (stag == null) {
                    Log.Warn($"{Tag}no hay ciervo en esta sala");
                    break;
                }

                stag.FsmVariables.FindFsmString("To Scene").Value = args[1];
                stag.FsmVariables.FindFsmInt("To Position").Value = int.Parse(args[2]);
                hero.RelinquishControl();
                stag.SetState("Fade");
                break;
            case "nailtouch":
                // nailtouch <objeto>: como si el aguijón de este jugador tocara esa copia (sin vida propia)
                var touched = GameObject.Find(string.Join(" ", args.Skip(1)));
                Log.Info($"{Tag}aguijón simulado a {(touched != null ? touched.name : "nada")}");
                if (touched != null) {
                    HKMultiplayer.Game.Scene.EnemySync.OnNailTouch(touched);
                }

                break;
            case "spritewatch":
                // spritewatch <segundos> <texto>: cada cambio del sprite dibujado (al final del frame) de los
                // SpriteRenderer cuyo objeto, sprite o textura contiene el texto (p. ej. "orb" para el orbe de alma)
                StartCoroutine(WatchSprites(ParseFloat(args[1]), string.Join(" ", args.Skip(2))));
                break;
            case "tk2dwatch":
                // tk2dwatch <segundos> <objeto>: cada cambio de animación, cuadro, visibilidad o posición (más de media
                // unidad) de un sprite tk2d y de sus hijos con sprite (al final del frame)
                StartCoroutine(WatchTk2d(ParseFloat(args[1]), string.Join(" ", args.Skip(2))));
                break;
            case "scenetrace":
                // scenetrace <segundos>: sala, cambio de sala y posición del caballero cada 0,2 s
                StartCoroutine(TraceScenes(ParseFloat(args[1])));
                break;
            case "invulwatch":
                // invulwatch <segundos>: registra cuándo empieza y acaba la invulnerabilidad (p. ej. al revivir)
                StartCoroutine(WatchInvulnerable(ParseFloat(args[1])));
                break;
            case "burst":
                // burst <nombre> <cuántas> <segundos entre una y otra>: capturas seguidas (nombre-1, nombre-2...)
                StartCoroutine(Burst(args[1], int.Parse(args[2]), ParseFloat(args[3])));
                break;
            case "fpscap":
                // fpscap <fps>: limita los FPS (-1 = sin límite)
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = int.Parse(args[1]);
                break;
            case "allocrate":
                StartCoroutine(MeasureAllocations(ParseFloat(args[1])));
                break;
            case "modalloc":
                // modalloc <segundos>: memoria que crea el mod por parte y por sistema (KB/s), además del tiempo
                StartCoroutine(MeasureModAllocations(ParseFloat(args[1])));
                break;
            case "frametime":
                StartCoroutine(MeasureFrames(ParseFloat(args[1])));
                break;
            case "desync":
                // desync <campo> <valor>: cambia un dato compartido solo aquí, sin enviarlo
                Log.Info($"{Tag}desync {args[1]}={args[2]}: {(runner.Progress.TestDesync(args[1], int.Parse(args[2])) ? "cambiado" : "no existe")}");
                break;
            case "syncdigest":
                // syncdigest: fuerza la comparación del resumen de la sala con el otro PC y registra el resultado
                Log.Info($"{Tag}syncdigest: {runner.Desync.TestCompare()}");
                break;
            case "syncbreak":
                // syncbreak <clave> <valor> | clear: estropea una entrada solo en el resumen de este PC
                Log.Info($"{Tag}syncbreak: {runner.Desync.TestBreak(args[1], args.Length > 2 ? args[2] : "0")}");
                break;
            case "silentkill":
                // silentkill <nombre>: mata a un enemigo solo en este PC, sin avisar
                Log.Info($"{Tag}silentkill {string.Join(" ", args.Skip(1))}: {runner.Enemies.TestSilentKill(string.Join(" ", args.Skip(1)))}");
                break;
            case "modcost":
                // modcost <segundos>: tiempo del mod por frame y por partes (media/peor en ms) y frames del juego entero
                StartCoroutine(MeasureModCost(ParseFloat(args[1])));
                break;
            case "chatopen":
            case "chatclose":
                // Abre o cierra el campo del chat como Enter y Esc
                runner.Chat.TestToggle(args[0] == "chatopen");
                Log.Info($"{Tag}chat abierto={runner.Chat.IsOpen} caballero acepta teclas={hero.acceptingInput}");
                break;
            case "chat":
                // chat <texto>: envía ese mensaje de chat como si se escribiera
                Log.Info($"{Tag}chat {(runner.Chat.Send(string.Join(" ", args.Skip(1))) ? "enviado" : "no enviado")} " +
                         $"abierto={runner.Chat.IsOpen} recibidos={runner.Chat.Received}");
                break;
            case "quickmsg":
                // quickmsg <0 aquí|1 ayuda|2 espera|3 a por él>: envía ese mensaje rápido como con el mapa rápido
                Log.Info($"{Tag}mensaje rápido {(runner.QuickChat.Send(byte.Parse(args[1])) ? "enviado" : "no enviado")} " +
                         $"(enviados={runner.QuickChat.Sent} recibidos={runner.QuickChat.Received} marcas={runner.QuickChat.MarkersShown})");
                break;
            case "trackpartner":
                StartCoroutine(Track(ParseFloat(args[1]), self: false));
                break;
            case "liftgap":
                // liftgap <segundos> <objeto>: altura del compañero y del caballero propios sobre el objeto (un ascensor)
                // en cada frame mientras se mueve
                StartCoroutine(LiftGap(ParseFloat(args[1]), string.Join(" ", args.Skip(2))));
                break;
            case "trackself":
                // Lo mismo con el caballero local
                StartCoroutine(Track(ParseFloat(args[1]), self: true));
                break;
            case "pause":
                // Abre o cierra el menú de pausa como la tecla Esc
                UIManager.instance.TogglePauseGame();
                break;
            case "mpmenu":
                // Abre el menú Multijugador (como su botón del menú principal)
                HKMultiplayer.UI.MultiplayerMenu.Instance?.TestOpen();
                break;
            case "pausemp":
                // Abre Multijugador desde el menú de pausa
                HKMultiplayer.UI.SessionMenu.Instance?.TestOpen();
                break;
            case "mpclick":
                // mpclick <texto del botón>
                if (VisibleMenu()?.TestClick(string.Join(" ", args.Skip(1))) != true) {
                    Log.Warn($"{Tag}no hay botón visible '{string.Join(" ", args.Skip(1))}'");
                }

                break;
            case "mptype":
                // mptype <etiqueta>|<texto>
                var typed = string.Join(" ", args.Skip(1)).Split('|');
                if (VisibleMenu()?.TestType(typed[0], typed.Length > 1 ? typed[1] : "") != true) {
                    Log.Warn($"{Tag}no hay campo visible '{typed[0]}'");
                }

                break;
            case "uidump":
                // uidump [profundidad]: jerarquía del menú principal con sus componentes
                // uidump [profundidad] [ruta bajo el canvas de la interfaz]
                var ui = UIManager.instance;
                var root = args.Length > 2 ? (args[2] == "/" ? ui.UICanvas.transform : args[2] == "@pause" ? ui.pauseMenuScreen.transform : ui.UICanvas.transform.Find(args[2])) : ui.mainMenuScreen.transform;
                Dump(root, 0, args.Length > 1 ? int.Parse(args[1]) : 4);
                break;
            case "mppage":
                // mppage <partida|ajustes|ajustes2|compañeros>: página del panel Multijugador de la pausa
                if (HKMultiplayer.UI.SessionMenu.Instance?.TestPage(args[1]) != true) {
                    Log.Warn($"{Tag}no hay página '{args[1]}'");
                }

                break;
            case "mpoption":
                // mpoption <inicio de la etiqueta>[|pasos]: avanza esa opción del menú visible como la flecha derecha
                var optionArgs = string.Join(" ", args.Skip(1)).Split('|');
                var optionValue = VisibleMenu()?.TestOption(optionArgs[0], optionArgs.Length > 1 ? int.Parse(optionArgs[1]) : 1);
                Log.Info(optionValue != null ? $"{Tag}opción {optionArgs[0]} = {optionValue}" : $"{Tag}no hay opción '{optionArgs[0]}'");
                break;
            case "mpoptions":
                // Opciones del menú visible con su valor
                foreach (var line in VisibleMenu()?.TestDescribeOptions() ?? Enumerable.Empty<string>()) {
                    Log.Info($"{Tag}opción {line}");
                }

                break;
            case "settings":
                // Ajustes de la partida que rigen en este PC
                Log.Info($"{Tag}ajustes {HKMultiplayer.Game.Features.HostSettings.Current.Describe()}");
                break;
            case "party":
                // Estado de revivir: caído, cuerpo, viaje, progreso y estado de cada jugador
                Log.Info($"{Tag}revivir {runner.Revive.Describe()}");
                break;
            case "partnermap":
                // Compañeros en el mapa: lo último enviado y, de cada compañero, su sala, su punto y si su icono se ve
                Log.Info($"{Tag}mapa {runner.PartnerMap.Describe()}");
                break;
            case "goto":
                // goto <nombre>|#<id>: "Ir con ..." como desde el panel (se hace al jugar, sin pausa). Con #<id> se pide
                // aunque ese jugador ya no esté (como un panel que aún lo mostraba)
                var goToName = string.Join(" ", args.Skip(1));
                var goToId = goToName.StartsWith("#") ? ushort.Parse(goToName.Substring(1))
                    : runner.Party.Members.FirstOrDefault(m => m.Name == goToName)?.Id ?? 0;
                var goToError = goToId == 0 ? $"no hay nadie llamado '{goToName}'" : runner.Travel.Request(goToId);
                Log.Info($"{Tag}ir con {goToName}: {goToError ?? "aceptado"}");
                break;
            case "warp":
                // warp <sala> <x> <y>: viaja a esa sala y punto sin puerta (como "Ir con ..."), p. ej. a un sueño
                if (!Warp.Begin(args[1], new Vector3(ParseFloat(args[2]), ParseFloat(args[3]), 0f))) {
                    Log.Warn($"{Tag}ahora no se puede viajar");
                }

                break;
            case "travel":
                // Estado de "Ir con ...": lo pedido, el viaje y el último suelo pisado (lo que se responde)
                Log.Info($"{Tag}ir con {runner.Travel.Describe()}");
                break;
            case "enemybars":
                Log.Info($"{Tag}barras de enemigos {runner.EnemyBars.Describe()}");
                break;
            case "partystate":
                // Estado de cada jugador según el host (en pie, caído, en cinemática, en sueño)
                Log.Info($"{Tag}estado {runner.Party.DescribeAll()}");
                break;
            case "cutscenes":
                // Cinemática compartida en curso, votos, quién fue llevado y (en el host) quién ve cada una
                Log.Info($"{Tag}cinemáticas {runner.Cutscenes.Describe()}");
                break;
            case "dreams":
                // Sueños: si está en uno y las entradas a sueños de la sala con su estado
                Log.Info($"{Tag}sueños {runner.Dreams.Describe()}");
                break;
            case "dreamhit":
                // dreamhit [encender]: como golpear con el aguijón onírico la entrada a un sueño de la sala; con
                // "encender", si ninguna está encendida se enciende la primera (luego otro dreamhit la golpea)
                Log.Info($"{Tag}golpe onírico: {(runner.Dreams.TestDreamHit(args.Length > 1) ? "sí" : "no hay entrada")}");
                break;
            case "presentation":
                // Presentación de jefe: si este PC avisó, quién tiene quieto al caballero local
                Log.Info($"{Tag}presentación {runner.Presentations.Describe()} " +
                         $"control={(hero.controlReqlinquished ? "quitado" : "suyo")}");
                break;
            case "presentlock":
                // presentlock on|off: avisa a la sala como si un jefe de este PC empezara (o acabara) su presentación
                runner.Presentations.TestSend(args.Length > 1 && args[1] == "on");
                break;
            case "cinematic":
                // Reproductores de vídeo de la escena: si su vídeo va, dónde se dibuja y cómo está el fundido de la cámara
                var flagsAll = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                foreach (var player in HKMultiplayer.Util.Compat.FindObjectsByType<CinematicPlayer>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                    var video = player.GetComponents<Component>().FirstOrDefault(c => c.GetType().Name == "VideoPlayer");
                    var meshRenderer = player.GetComponent<MeshRenderer>();
                    Log.Info($"{Tag}vídeo {player.name} tipo={player.videoType} activo={player.isActiveAndEnabled} " +
                             $"disparado={typeof(CinematicPlayer).GetField("videoTriggered", flagsAll)?.GetValue(player)} " +
                             $"reproduciendo={typeof(CinematicPlayer).GetField("isPlaying", flagsAll)?.GetValue(player)} " +
                             $"malla={(meshRenderer != null && meshRenderer.enabled)} unity={(video != null ? $"{video.GetType().GetProperty("isPlaying")?.GetValue(video)} t={video.GetType().GetProperty("time")?.GetValue(video)}" : "-")} " +
                             $"pos={player.transform.position} capa={player.gameObject.layer}");
                }

                var cams = GameCameras.instance;
                Log.Info($"{Tag}cámara pos={cams?.mainCamera?.transform.position} fundido={cams?.cameraFadeFSM?.ActiveStateName} " +
                         $"hud={cams?.hudCamera?.isActiveAndEnabled} estado={GameManager.instance.gameState} " +
                         $"ui={UIManager.instance?.uiState} omitir={GameManager.instance.inputHandler.skipMode}");
                break;
            case "skins":
                // Skin propia, las cargadas, la que lleva cada uno y qué textura dibuja cada caballero
                Log.Info($"{Tag}skins {runner.Skins.Describe()}");
                break;
            case "skin":
                // skin <nombre de la carpeta>|normal: elige la skin propia (como en el panel)
                var skinName = string.Join(" ", args.Skip(1));
                HKMultiplayer.Game.Features.Skins.SelectLocalSkin(skinName == "normal" ? string.Empty : skinName);
                break;
            case "skinshow":
                // skinshow si|no: ver o no las skins de los demás en este PC
                HKMultiplayer.Game.Features.Skins.SetShowOthers(args.Length < 2 || args[1] != "no");
                break;
            case "charmupdate":
                // Como cambiar de amuletos en un banco: el caballero aplica los equipados (p. ej. sale Grimmchild)
                hero.CharmUpdate();
                PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
                PlayMakerFSM.BroadcastEvent("CHARM INDICATOR CHECK");
                break;
            case "senders":
                // senders <evento>: FSM de la sala (también inactivas) que mandan ese aviso, con su estado y su destino
                var wanted = string.Join(" ", args.Skip(1));
                foreach (var fsm in HKMultiplayer.Util.Compat.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                    foreach (var state in fsm.FsmStates) {
                        foreach (var action in state.Actions) {
                            var sent = action switch {
                                HutongGames.PlayMaker.Actions.SendEventByName byName => byName.sendEvent?.Value,
                                HutongGames.PlayMaker.Actions.SendEvent plain => plain.sendEvent?.Name,
                                _ => null
                            };
                            if (sent == wanted) {
                                Log.Info($"{Tag}manda {fsm.gameObject.name}/{fsm.FsmName} [{state.Name}] {action.GetType().Name} " +
                                         $"actual={fsm.ActiveStateName} activo={fsm.gameObject.activeInHierarchy}");
                            }
                        }
                    }
                }

                break;
            case "listeners":
                // listeners <evento>: FSM de la sala (también inactivas) que cambian de estado con ese aviso, con su estado
                var heard = string.Join(" ", args.Skip(1));
                foreach (var fsm in HKMultiplayer.Util.Compat.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                    var where = fsm.FsmGlobalTransitions.Any(t => t.EventName == heard)
                        ? "global"
                        : fsm.FsmStates.FirstOrDefault(s => s.Transitions.Any(t => t.EventName == heard))?.Name;
                    if (where != null) {
                        Log.Info($"{Tag}escucha {fsm.gameObject.name}/{fsm.FsmName} [{where}] actual={fsm.ActiveStateName} " +
                                 $"activo={fsm.gameObject.activeInHierarchy}");
                    }
                }

                break;
            case "langgiven":
                // langgiven <texto>: si ese texto de menú tiene pareja apuntada para volver a rotularlo
                Log.Info($"{Tag}rótulo '{string.Join(" ", args.Skip(1))}': {HKMultiplayer.UI.Lang.DescribeGiven(string.Join(" ", args.Skip(1)))}");
                break;
            case "langsave":
                // langsave <código>: guarda el idioma del juego como desde Opciones (vale al volver a abrirlo)
                GameManager.instance.gameSettings.gameLanguage = (GlobalEnums.SupportedLanguages) Enum.Parse(typeof(GlobalEnums.SupportedLanguages), args[1]);
                GameManager.instance.gameSettings.SaveGameOptionsSettings();
                Log.Info($"{Tag}idioma guardado {args[1]}");
                break;
            case "langfind":
                // langfind <texto>: claves del juego (hoja/clave) cuyo texto, en el idioma actual, es ese (sin mayúsculas)
                var langText = string.Join(" ", args.Skip(1)).Trim();
                var langFound = 0;
                foreach (var sheet in Array.Empty<string>()) {
                    foreach (var key in Array.Empty<string>()) {
                        var text = global::Language.Language.Get(key, sheet);
                        if (text != null && string.Equals(text.Trim(), langText, StringComparison.OrdinalIgnoreCase) && langFound++ < 12) {
                            Log.Info($"{Tag}clave {sheet} {key}");
                        }
                    }
                }

                Log.Info($"{Tag}claves con '{langText}': {langFound}");
                break;
            case "statuenames":
                // statuenames: cada estatua de la sala con su sala de jefe, la clave y la hoja de su nombre y el texto en el idioma actual
                foreach (var statue in HKMultiplayer.Util.Compat.FindObjectsByType<BossStatue>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                    var details = statue.bossDetails;
                    var nameText = !string.IsNullOrEmpty(details.nameKey) && global::Language.Language.Has(details.nameKey, details.nameSheet)
                        ? global::Language.Language.Get(details.nameKey, details.nameSheet) : "(no existe)";
                    Log.Info($"{Tag}estatua {statue.bossScene?.sceneName ?? "-"} | {details.nameSheet} | {details.nameKey} | {nameText}");
                    var dreamDetails = statue.dreamBossDetails;
                    var dreamText = !string.IsNullOrEmpty(dreamDetails.nameKey) && global::Language.Language.Has(dreamDetails.nameKey, dreamDetails.nameSheet)
                        ? global::Language.Language.Get(dreamDetails.nameKey, dreamDetails.nameSheet) : "(no existe)";
                    Log.Info($"{Tag}estatua {statue.dreamBossScene?.sceneName ?? "-"} | {dreamDetails.nameSheet} | {dreamDetails.nameKey} | {dreamText}");
                }

                break;
            case "langget":
                // langget <hoja> <clave>: texto del juego en su idioma (p. ej. "Titles FALSE_KNIGHT_MAIN")
                Log.Info($"{Tag}texto {args[1]}/{args[2]}=" + (global::Language.Language.Has(args[2], args[1])
                    ? global::Language.Language.Get(args[2], args[1]) : "(no existe)"));
                break;
            case "toggles":
                // Objetos que el juego enciende o apaga según un sí/no (DeactivateIf*, ActivateIf*): dato, valor y si están encendidos
                foreach (var toggle in HKMultiplayer.Util.Compat.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                    var typeName = toggle.GetType().Name;
                    if (!typeName.StartsWith("DeactivateIfPlayerdata") && !typeName.StartsWith("ActivateIfPlayerdata")) {
                        continue;
                    }

                    var boolName = toggle.GetType().GetField("boolName")?.GetValue(toggle) as string;
                    Log.Info($"{Tag}interruptor {toggle.name} {typeName} {boolName}={(string.IsNullOrEmpty(boolName) ? "-" : PlayerData.instance.GetBool(boolName).ToString())} " +
                             $"encendido={toggle.gameObject.activeSelf}");
                }

                break;
            case "langset":
                // langset <código>: cambia el idioma del juego como desde el menú (p. ej. EN, ES, FR)
                Log.Info($"{Tag}idioma {args[1]}: {(global::Language.Language.SwitchLanguage(args[1]))}");
                GameManager.instance.RefreshLocalization();
                break;
            case "covers":
                // Lo que se dibuja delante de la cámara y la tapa (grande, sobre su centro): máscaras de zonas ocultas...
                var view = GameCameras.instance.mainCamera.transform.position;
                foreach (var drawn in HKMultiplayer.Util.Compat.FindObjectsByType<Renderer>(FindObjectsSortMode.None)) {
                    var area = drawn.bounds;
                    if (!drawn.enabled || area.size.x < 4f || area.size.y < 3f || view.x < area.min.x || view.x > area.max.x ||
                        view.y < area.min.y || view.y > area.max.y) {
                        continue;
                    }

                    var fsms = string.Join(",", drawn.GetComponents<PlayMakerFSM>().Select(f => f.FsmName + ":" + f.ActiveStateName));
                    Log.Info($"{Tag}tapa {drawn.name} padre={(drawn.transform.parent != null ? drawn.transform.parent.name : "-")} " +
                             $"tipo={drawn.GetType().Name} z={drawn.transform.position.z:0.0} caja={area.min:F1}-{area.max:F1} " +
                             $"color={(drawn is SpriteRenderer sprite ? sprite.color.ToString() : "-")} fsm=[{fsms}] " +
                             $"comp=[{string.Join(",", drawn.GetComponents<Component>().Select(c => c.GetType().Name))}]");
                }

                break;
            case "transitions":
                // FSM de la sala con un cambio de sala (BeginSceneTransition): a qué sala, por qué puerta y cómo se ve
                foreach (var fsm in HKMultiplayer.Util.Compat.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
                    foreach (var state in fsm.FsmStates) {
                        foreach (var action in state.Actions) {
                            if (action is HutongGames.PlayMaker.Actions.BeginSceneTransition transition) {
                                Log.Info($"{Tag}cambio {fsm.gameObject.name}/{fsm.FsmName} [{state.Name}] -> " +
                                         $"{transition.sceneName.Value}/{transition.entryGateName.Value} " +
                                         $"{transition.visualization.Value} actual={fsm.ActiveStateName} " +
                                         $"activo={fsm.gameObject.activeInHierarchy}");
                            }
                        }
                    }
                }

                break;
            case "focus":
                // focus <segundos>: como mantener Focus (para revivir)
                runner.Revive.TestFocus(ParseFloat(args[1]));
                break;
            case "tpbody":
                // El caballero va junto al cuerpo de un caído de la sala
                if (runner.Revive.TestBodyPosition(out var bodyPosition)) {
                    hero.transform.position = new Vector3(bodyPosition.x, bodyPosition.y + 0.2f, hero.transform.position.z);
                } else {
                    Log.Warn($"{Tag}no hay cuerpos en la sala");
                }

                break;
            case "heal":
                // Vida llena como al curarse (el HUD del juego se actualiza, a diferencia de pdset)
                hero.AddHealth(PlayerData.instance.maxHealth - PlayerData.instance.health);
                break;
            case "soul":
                // soul <cantidad>: alma para el caballero (como al golpear)
                hero.AddMPCharge(int.Parse(args[1]));
                break;
            case "shades":
                Log.Info($"{Tag}sombras {runner.Shades.Describe()}");
                break;
            case "hitshade":
                // hitshade <daño>: aguijonazo del caballero de este PC a la sombra más cercana (propia o de un compañero)
                Log.Info($"{Tag}golpe a la sombra: {(runner.Shades.TestHitNearest(int.Parse(args[1])) ? "sí" : "no hay sombra")}");
                break;
            case "killshade":
                // Mata la copia de la sombra de un compañero en la sala, como al golpearla
                Log.Info($"{Tag}sombra de compañero derrotada: {(runner.Shades.TestKillCopy() ? "sí" : "no había")}");
                break;
            case "bossbar":
                Log.Info($"{Tag}jefes {runner.BossBar.Describe()}");
                break;
            case "vitals":
                // Vida y alma recibidas de cada compañero
                foreach (var member in runner.Party.Members) {
                    var vitals = runner.Vitals.Get(member.Id);
                    Log.Info($"{Tag}vida {member.Name}: " + (vitals == null
                        ? "sin datos"
                        : $"{vitals.Health}/{vitals.MaxHealth} azules={vitals.Blue} alma={vitals.Soul}/{vitals.MaxSoul} " +
                          $"zona={HKMultiplayer.Game.Features.Zones.Name(vitals.Zone)}"));
                }

                break;
            case "spriteof":
                // spriteof <nombre>: sprite que muestra ahora cada objeto con ese nombre (p. ej. "Health 1" del HUD)
                foreach (var drawn in Resources.FindObjectsOfTypeAll<tk2dSprite>()
                             .Where(t => t.gameObject.scene.IsValid() && t.name == string.Join(" ", args.Skip(1)))) {
                    var definition = drawn.CurrentSprite;
                    Log.Info($"{Tag}muestra {drawn.name}: {drawn.Collection?.name}/{definition?.name} " +
                             $"escala=({drawn.transform.lossyScale.x:0.00},{drawn.transform.lossyScale.y:0.00})");
                }

                break;
            case "spritesusing": {
                // spritesusing <texto>: objetos de la sala que dibujan ahora un sprite de tk2d cuyo nombre o colección
                // contiene el texto (p. ej. "frame" o "Soulorb": qué colección pinta cada parte del HUD)
                var text = string.Join(" ", args.Skip(1));
                foreach (var drawn in Resources.FindObjectsOfTypeAll<tk2dSprite>().Where(t => t.gameObject.scene.IsValid())) {
                    var definition = drawn.CurrentSprite;
                    var collectionName = drawn.Collection != null ? drawn.Collection.name : "-";
                    if (definition == null || definition.name.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0 &&
                        collectionName.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) {
                        continue;
                    }

                    var tex = definition.material != null ? definition.material.mainTexture : null;
                    // El material con el que se dibuja de verdad (puede ser una copia propia del objeto, no el de la colección)
                    var shared = drawn.GetComponent<Renderer>()?.sharedMaterial;
                    Log.Info($"{Tag}dibuja {drawn.transform.parent?.name}/{drawn.name}: {collectionName}/{definition.name} " +
                             $"activo={drawn.gameObject.activeInHierarchy} textura={(tex != null ? tex.name : "-")} " +
                             $"material={(shared != null ? shared.name : "-")} con={(shared?.mainTexture != null ? shared.mainTexture.name : "-")} " +
                             $"es_de_la_coleccion={(shared != null && drawn.Collection != null && (drawn.Collection.materials.Contains(shared) || (drawn.Collection.materialInsts?.Contains(shared) ?? false)))}");
                }

                break;
            }
            case "collections":
                // collections <texto>: colecciones de sprites cargadas cuyo nombre lo contiene
                foreach (var collection in Resources.FindObjectsOfTypeAll<tk2dSpriteCollectionData>()
                             .Where(c => c.name.IndexOf(string.Join(" ", args.Skip(1)), StringComparison.OrdinalIgnoreCase) >= 0)) {
                    Log.Info($"{Tag}colección {collection.name} ({collection.spriteDefinitions.Length} sprites)");
                }

                break;
            case "hudsprite":
                // hudsprite <full|empty|blue> <sprite>: cambia el sprite de las máscaras del HUD del compañero
                var kind = args[1] switch {
                    "empty" => HKMultiplayer.UI.HudSprites.Kind.Empty,
                    "blue" => HKMultiplayer.UI.HudSprites.Kind.Blue,
                    _ => HKMultiplayer.UI.HudSprites.Kind.Full
                };
                Log.Info($"{Tag}sprite {args[2]}: {(HKMultiplayer.UI.HudSprites.Override(kind, args[2]) ? "puesto" : "no existe")}");
                runner.Hud.RefreshSprites();
                break;
            case "hudrot":
                // hudrot <grados>: giro de los sprites guardados girados en el atlas
                HKMultiplayer.UI.HudSprites.RotatedAngle = ParseFloat(args[1]);
                runner.Hud.RefreshSprites();
                break;
            case "sprites":
                // sprites <colección>[|texto]: sprites de una colección de tk2d (p. ej. "HUD Cln") con su tamaño
                var spriteArgs = string.Join(" ", args.Skip(1)).Split('|');
                foreach (var collection in Resources.FindObjectsOfTypeAll<tk2dSpriteCollectionData>()
                             .Where(c => c.name == spriteArgs[0] || c.spriteCollectionName == spriteArgs[0]).Take(1)) {
                    foreach (var definition in collection.spriteDefinitions) {
                        if (spriteArgs.Length > 1 &&
                            definition.name.IndexOf(spriteArgs[1], StringComparison.OrdinalIgnoreCase) < 0) {
                            continue;
                        }

                        var tex = definition.material != null ? definition.material.mainTexture : null;
                        Log.Info($"{Tag}sprite {definition.name} girado={definition.flipped} " +
                                 $"uv=[{string.Join(" ", definition.uvs.Select(uv => $"{uv.x:0.000},{uv.y:0.000}"))}] " +
                                 $"textura={(tex != null ? $"{tex.name} {tex.width}x{tex.height}" : "-")}");
                    }
                }

                break;
            case "clips":
                // clips [texto]: animaciones del caballero con sus fotogramas
                foreach (var clip in hero.GetComponent<tk2dSpriteAnimator>().Library.clips) {
                    if (clip == null || args.Length > 1 && clip.name.IndexOf(args[1], StringComparison.OrdinalIgnoreCase) < 0) {
                        continue;
                    }

                    Log.Info($"{Tag}clip {clip.name} modo={clip.wrapMode} fps={clip.fps} fotogramas=" +
                             string.Join(",", clip.frames.Select(f => f.spriteCollection.spriteDefinitions[f.spriteId].name)));
                }

                break;
            case "effects":
                // Efectos del otro jugador enviados, recibidos y reproducidos ("effects reset": a cero)
                if (args.Length > 1 && args[1] == "reset") {
                    runner.Players.ResetEffectCounters();
                }

                Log.Info($"{Tag}{runner.Players.DescribeEffects()}");
                break;
            case "tree":
                // tree <profundidad> <ruta del objeto>: jerarquía de un objeto con sus componentes (p. ej. "Knight")
                var treeRoot = GameObject.Find(string.Join(" ", args.Skip(2)));
                if (treeRoot == null) {
                    Log.Warn($"{Tag}no existe '{string.Join(" ", args.Skip(2))}'");
                    break;
                }

                Dump(treeRoot.transform, 0, int.Parse(args[1]));
                break;
            case "ptree":
                // ptree <profundidad> <nombre>: como tree, pero busca también entre lo cargado e inactivo (prefabs del
                // pool, objetos de los amuletos); prefiere una copia de la sala al prefab
                var ptreeName = string.Join(" ", args.Skip(2));
                var ptreeRoot = FindLoaded(ptreeName);
                if (ptreeRoot == null) {
                    Log.Warn($"{Tag}no existe '{ptreeName}'");
                    break;
                }

                Log.Info($"{Tag}ptree {ptreeRoot.name} escena={(ptreeRoot.scene.IsValid() ? ptreeRoot.scene.name : "prefab")} " +
                         $"padre={(ptreeRoot.transform.parent != null ? ptreeRoot.transform.parent.name : "-")} " +
                         $"escala={ptreeRoot.transform.localScale} capa={ptreeRoot.layer}");
                Dump(ptreeRoot.transform, 0, int.Parse(args[1]));
                break;
            case "fsmvars":
                // fsmvars <nombre>: valores de las variables de todas las FSM del objeto y sus hijos (también prefabs)
                var varsRoot = FindLoaded(string.Join(" ", args.Skip(1)));
                if (varsRoot == null) {
                    Log.Warn($"{Tag}no existe '{string.Join(" ", args.Skip(1))}'");
                    break;
                }

                foreach (var fsm in varsRoot.GetComponentsInChildren<PlayMakerFSM>(true)) {
                    foreach (var variable in fsm.FsmVariables.GetAllNamedVariables()) {
                        Log.Info($"{Tag}var {fsm.gameObject.name}/{fsm.FsmName} {variable.Name}={variable}");
                    }
                }

                break;
            case "fakeupdate":
                // fakeupdate <versión>: como si GitHub dijera que la versión publicada más nueva es esa (aviso y menú)
                HKMultiplayer.Game.UpdateCheck.TestSetLatest(args[1]);
                Log.Info($"{Tag}versión más nueva de prueba: {args[1]}");
                break;
            case "bossscene":
                // bossscene: si el juego cree estar en una sala de jefe (el geo que sale entonces se recicla al momento)
                var bossScene = BossSceneController.Instance;
                Log.Info($"{Tag}bossscene={BossSceneController.IsBossScene} objeto=" +
                         $"{(bossScene != null ? bossScene.gameObject.name + " en " + bossScene.gameObject.scene.name : "-")}");
                break;
            case "spawnlog":
                // spawnlog <segundos>: registra cada objeto que sale del pool del juego durante ese tiempo
                _spawnLogUntil = Time.unscaledTime + ParseFloat(args[1]);
                HookPool();
                break;
            case "burston":
                // burston <prefab>|<nombre> <cuántas> <segundos>: ráfaga de capturas en cuanto sale del pool ese objeto
                // (en el PC que mueve al enemigo, el original; en los demás, su copia)
                var onArgs = string.Join(" ", args.Skip(1)).Split('|');
                var onRest = onArgs[1].Split(' ');
                _burstOnPrefab = onArgs[0];
                _burstOnName = onRest[0];
                _burstOnCount = int.Parse(onRest[1]);
                _burstOnGap = ParseFloat(onRest[2]);
                _burstOnInstance = this;
                HookPool();
                break;
            case "heroprefabs":
                // Objetos a los que apunta el caballero en sus campos (prefabs de amuletos, efectos) con su nombre
                foreach (var field in typeof(HeroController).GetFields(System.Reflection.BindingFlags.Public |
                                                                       System.Reflection.BindingFlags.NonPublic |
                                                                       System.Reflection.BindingFlags.Instance)) {
                    if (field.FieldType == typeof(GameObject) && field.GetValue(hero) is GameObject referenced && referenced != null) {
                        Log.Info($"{Tag}campo {field.Name}={referenced.name} " +
                                 $"{(referenced.scene.IsValid() ? referenced.transform.parent != null ? "hijo de " + referenced.transform.parent.name : "en escena" : "prefab")}");
                    }
                }

                break;
            case "darkness":
                // darkness: las cámaras (qué capas ven) y lo que ve la de la oscuridad (los recortes de luz)
                foreach (var camera in Camera.allCameras) {
                    var layers = Enumerable.Range(0, 32).Where(l => (camera.cullingMask & 1 << l) != 0)
                        .Select(l => $"{l}:{LayerMask.LayerToName(l)}");
                    Log.Info($"{Tag}cámara {camera.name} prof={camera.depth} textura={(camera.targetTexture != null ? camera.targetTexture.name : "-")} " +
                             $"capas=[{string.Join(",", layers)}]");
                }

                var darknessCamera = ((Component) null)
                    ?.GetComponent<Camera>();
                var darknessShown = 0;
                foreach (var renderer in HKMultiplayer.Util.Compat.FindObjectsByType<Renderer>(FindObjectsSortMode.None)) {
                    var inDarkness = darknessCamera != null && (darknessCamera.cullingMask & 1 << renderer.gameObject.layer) != 0;
                    if (!inDarkness && renderer.transform.parent?.name != "Vignette" && renderer.name != "Vignette" ||
                        darknessShown++ >= 30) {
                        continue;
                    }

                    var sprite = renderer is SpriteRenderer spriteRenderer && spriteRenderer.sprite != null
                        ? spriteRenderer.sprite.name : "-";
                    Log.Info($"{Tag}oscuridad {PathOf(renderer.transform)} capa={LayerMask.LayerToName(renderer.gameObject.layer)} " +
                             $"activo={renderer.enabled} sprite={sprite} shader={(renderer.sharedMaterial != null ? renderer.sharedMaterial.shader.name : "-")} " +
                             $"orden={renderer.sortingLayerName}/{renderer.sortingOrder} pos={renderer.transform.position} " +
                             $"escala={renderer.transform.lossyScale} tam={renderer.bounds.size}");
                }

                break;
            case "fsmdumpall":
                // fsmdumpall [carpeta]: todas las FSM de las salas cargadas a <carpeta>/<sala>.txt (por defecto
                // <persistentDataPath>/fsmdump)
                var dumpFolder = args.Length > 1 ? string.Join(" ", args.Skip(1))
                    : Path.Combine(Application.persistentDataPath, "fsmdump");
                Log.Info($"{Tag}fsmdumpall {FsmDumper.DumpLoadedScenes(dumpFolder)}");
                break;
            case "fsmdumpauto":
                // fsmdumpauto <carpeta>|no: escribe cada sala al activarse (si no está ya en la carpeta), antes de que su
                // lógica saque al caballero (las salas de sueño lo echan nada más cargar si no se entró soñando)
                FsmDumper.SetAuto(args.Length > 1 && args[1] != "no" ? string.Join(" ", args.Skip(1)) : null, this);
                Log.Info($"{Tag}fsmdumpauto {(args.Length > 1 ? args[1] : "no")}");
                break;
            case "scenelist":
                // scenelist: todas las salas del juego, una por línea
                foreach (var sceneName in FsmDumper.BuildSceneNames()) {
                    Log.Info($"{Tag}scene {sceneName}");
                }

                Log.Info($"{Tag}scenelist fin");
                break;
            case "fsmall":
                // fsmall <ruta del objeto>: acciones de todas las FSM del objeto y sus hijos, también inactivos. Si no
                // está en la sala, se busca por nombre entre todo lo cargado (prefabs del pool, como "Fireball Top"):
                // antes una copia ya creada (sus acciones tienen los valores con los que funciona) que el prefab
                var fsmName = string.Join(" ", args.Skip(1));
                var fsmRoot = FindLoaded(fsmName);
                if (fsmRoot == null) {
                    Log.Warn($"{Tag}no existe '{string.Join(" ", args.Skip(1))}'");
                    break;
                }

                foreach (var fsm in fsmRoot.GetComponentsInChildren<PlayMakerFSM>(true)) {
                    Log.Info($"{Tag}fsmall {fsm.gameObject.name}/{fsm.FsmName} inicio={fsm.Fsm.StartState}");
                    foreach (var state in fsm.FsmStates) {
                        var transitions = string.Join(", ", state.Transitions.Select(tr => $"{tr.EventName}->{tr.ToState}"));
                        Log.Info($"{Tag}fsmall   [{state.Name}] | {transitions}");
                        foreach (var action in state.Actions) {
                            var fields = action.GetType().GetFields(System.Reflection.BindingFlags.Public |
                                                                    System.Reflection.BindingFlags.Instance)
                                .Select(f => $"{f.Name}={DescribeValue(f.GetValue(action))}");
                            Log.Info($"{Tag}fsmall     {action.GetType().Name}: {string.Join(" ", fields)}");
                        }
                    }
                }

                break;
            case "questnpcs":
                // questnpcs: datos del mundo que miran al empezar las FSM de la sala (se vuelven a comprobar si cambian
                // en otro PC)
                foreach (var line in runner.QuestNpcs.Describe()) {
                    Log.Info($"{Tag}misión {line}");
                }

                break;
            case "fsmuses":
                // fsmuses <texto>: FSM de la sala (también inactivas) con alguna acción que nombra ese texto (p. ej. un
                // dato de la partida como "mrMushroomState"), con su estado actual y los estados donde sale
                var usesText = string.Join(" ", args.Skip(1));
                foreach (var fsm in Resources.FindObjectsOfTypeAll<PlayMakerFSM>()) {
                    if (!fsm.gameObject.scene.IsValid() || fsm.Fsm == null) {
                        continue;
                    }

                    var states = fsm.FsmStates.Where(s => s.Actions.Any(a => ActionMentions(a, usesText)))
                        .Select(s => s.Name).ToArray();
                    if (states.Length > 0) {
                        Log.Info($"{Tag}usa {PathOf(fsm.transform)}/{fsm.FsmName} " +
                                 $"activo={fsm.gameObject.activeInHierarchy} estado={fsm.ActiveStateName} en=[{string.Join(",", states)}]");
                    }
                }

                break;
            default:
                Log.Warn($"{Tag}orden desconocida '{args[0]}'");
                break;
        }
    }

    private static string DescribeStatus() {
        var runner = MultiplayerRunner.Instance;
        var gm = GameManager.instance;
        var hero = Knight.Instance;
        var text = new StringBuilder();
        text.Append($"scene={gm?.sceneName} ");
        if (hero != null) {
            var p = hero.transform.position;
            text.Append($"pos=({p.x:0.00},{p.y:0.00}) ");
        }

        var session = runner.Session;
        if (session == null) {
            text.Append("sesión=ninguna");
            return text.ToString();
        }

        text.Append($"sesión={(session.IsHost ? "host" : "cliente")} activa={session.IsActive} id={session.LocalId} " +
                    $"dueño={session.OwnerOf(gm?.sceneName)} ");
        text.Append($"rtt={session.Rtt * 1000:0}ms visibles={runner.Players.VisibleCount} jugadores=[");
        text.Append(string.Join(", ", session.Players.Select(p =>
            $"{p.Id}:{p.Name}@{(p.Scene.Length > 0 ? p.Scene : "-")}{(p.IsLocal ? "*" : "")}")));
        text.Append(']');
        var partner = runner.Players.FirstVisibleId();
        if (partner != 0 && runner.Players.TryGetAvatarPosition(partner, out var position) &&
            runner.Players.TryGetBufferStats(partner, out var delay, out var jitter)) {
            text.Append($" compañero=({position.x:0.00},{position.y:0.00}) retraso={delay:0.0}t variación={jitter:0.0}t");
        }

        return text.ToString();
    }

    /// <summary>Menú del mod que se está viendo.</summary>
    private static HKMultiplayer.UI.GameStyledMenu VisibleMenu() =>
        HKMultiplayer.Util.Compat.FindObjectsByType<HKMultiplayer.UI.GameStyledMenu>(FindObjectsSortMode.None).FirstOrDefault(m => m.isActiveAndEnabled);

    /// <summary>
    /// Un objeto por nombre o ruta: activo en la sala, o entre todo lo cargado (prefabs del pool, objetos inactivos). Antes
    /// una copia ya creada (sus acciones tienen los valores con los que funciona) que el prefab; nunca las copias del mod.
    /// </summary>
    private static GameObject FindLoaded(string name) {
        var found = GameObject.Find(name);
        if (found != null) {
            return found;
        }

        var loaded = Resources.FindObjectsOfTypeAll<GameObject>()
            .Where(g => !g.transform.root.name.StartsWith("HKMultiplayer", StringComparison.Ordinal) &&
                        !g.transform.root.name.StartsWith("Jugador remoto", StringComparison.Ordinal))
            .ToArray();
        return loaded.FirstOrDefault(g => g.scene.IsValid() && (g.name == name || g.name == name + "(Clone)")) ??
               loaded.FirstOrDefault(g => g.name == name);
    }

    private static void Dump(Transform node, int depth, int maxDepth) {
        var components = string.Join(",", node.GetComponents<Component>().Select(c => c.GetType().Name));
        var text = node.GetComponent<UnityEngine.UI.Text>();
        var rect = node as RectTransform;
        Log.Info($"{Tag}ui {new string(' ', depth * 2)}{node.name} [{components}]" +
                 (rect != null ? $" pos={rect.anchoredPosition} size={rect.sizeDelta}" : "") +
                 (text != null ? $" texto='{text.text}' fuente={text.font?.name} tamaño={text.fontSize}" : "") +
                 (rect == null ? $" capa={node.gameObject.layer} local={node.localPosition} escala={node.localScale}" : "") +
                 (node.GetComponent<PlayMakerFSM>() != null
                     ? " fsm=" + string.Join(",", node.GetComponents<PlayMakerFSM>().Select(f => f.FsmName))
                     : "") +
                 (node.gameObject.activeSelf ? "" : " (inactivo)"));
        if (depth >= maxDepth) {
            return;
        }

        foreach (Transform child in node) {
            Dump(child, depth + 1, maxDepth);
        }
    }

    private static void HookPool() {
        if (_spawnLogHooked) {
            return;
        }

        _spawnLogHooked = true;
        On.ObjectPool.Spawn_GameObject_Transform_Vector3_Quaternion += (orig, prefab, parent, position, rotation) => {
            var spawned = orig(prefab, parent, position, rotation);
            if (Time.unscaledTime < _spawnLogUntil && prefab != null) {
                Log.Info($"{Tag}pool {prefab.name} en {(spawned != null ? spawned.transform.position : position)}");
            }

            if (_burstOnPrefab != null && prefab != null && prefab.name == _burstOnPrefab && _burstOnInstance != null) {
                _burstOnPrefab = null;
                Log.Info($"{Tag}sale {prefab.name}: ráfaga {_burstOnName}");
                _burstOnInstance.StartCoroutine(Burst(_burstOnName, _burstOnCount, _burstOnGap));
            }

            return spawned;
        };
        // Quién apaga cada pieza de geo mientras dura el registro
    }

    /// <summary>Registra la sala activa, si se está cambiando de sala y la posición del caballero cada 0,2 s (orden scenetrace).</summary>
    private IEnumerator TraceEnemy(float seconds, string name) {
        var until = Time.unscaledTime + seconds;
        while (Time.unscaledTime < until) {
            foreach (var health in HKMultiplayer.Util.Compat.FindObjectsByType<HealthManager>(FindObjectsSortMode.None)) {
                if (!health.name.StartsWith(name, StringComparison.Ordinal)) {
                    continue;
                }

                var renderer = health.GetComponent<MeshRenderer>();
                var states = string.Join(",", health.GetComponents<PlayMakerFSM>().Select(f => $"{f.FsmName}:{f.ActiveStateName}"));
                var position = health.transform.position;
                var animator = health.GetComponent<tk2dSpriteAnimator>();
                Log.Info($"{Tag}traza {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} {health.name} " +
                         $"pos=({position.x:0.00};{position.y:0.00}) escala={health.transform.localScale.x:0.##} " +
                         $"ve={(renderer != null && renderer.enabled)} anim={animator?.CurrentClip?.name} {states}");
            }

            yield return new WaitForSecondsRealtime(0.1f);
        }
    }

    private IEnumerator TraceObject(float seconds, string name) {
        var until = Time.unscaledTime + seconds;
        while (Time.unscaledTime < until) {
            var found = GameObject.Find(name);
            if (found != null) {
                var position = found.transform.position;
                var states = string.Join(",", found.GetComponents<PlayMakerFSM>().Select(f => $"{f.FsmName}:{f.ActiveStateName}{(f.enabled ? "" : "(parada)")}"));
                var body = found.GetComponent<Rigidbody2D>();
                var physics = body == null ? $" giro={found.transform.eulerAngles.z:0}" :
                    $" vel=({body.velocity.x:0.0};{body.velocity.y:0.0}) giro={found.transform.eulerAngles.z:0} " +
                    $"angvel={body.angularVelocity:0} {body.bodyType}{(body.simulated ? "" : " sin simular")} " +
                    $"grav={body.gravityScale:0.0} rest={body.constraints}" +
                    $" retroceso={(found.GetComponent<Recoil>() is { } recoil ? recoil.freezeInPlace ? "congelado" : "normal" : "-")}";
                Log.Info($"{Tag}trazaobj {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} {found.name} " +
                         $"pos=({position.x:0.00};{position.y:0.00}){physics} {states}");
            }

            yield return new WaitForSecondsRealtime(0.1f);
        }
    }

    private static IEnumerator TraceScenes(float seconds) {
        var start = Time.unscaledTime;
        var next = 0f;
        var lastScene = string.Empty;
        while (Time.unscaledTime - start < seconds) {
            var gm = GameManager.instance;
            var hero = Knight.Instance;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (scene != lastScene || Time.unscaledTime >= next) {
                next = Time.unscaledTime + 0.2f;
                lastScene = scene;
                var p = hero != null ? hero.transform.position : Vector3.zero;
                Log.Info($"{Tag}traza {Time.unscaledTime - start:0.00} s sala={scene} cambiando={gm?.IsInSceneTransition} " +
                         $"estado={gm?.gameState} pos=({p.x:0.0},{p.y:0.0}) transitioning={hero?.cState.transitioning}");
            }

            yield return null;
        }
    }

    private static IEnumerator WatchSprites(float seconds, string text) {
        bool Matches(SpriteRenderer r) =>
            r.name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ||
            r.sprite != null && (r.sprite.name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 r.sprite.texture.name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);

        var watched = Resources.FindObjectsOfTypeAll<SpriteRenderer>()
            .Where(r => r != null && r.gameObject.scene.IsValid() && Matches(r)).ToArray();
        Log.Info($"{Tag}sprites vigilados: {watched.Length}");
        var last = new Sprite[watched.Length];
        var lastShown = new bool[watched.Length];
        var start = Time.unscaledTime;
        var endOfFrame = new WaitForEndOfFrame();
        while (Time.unscaledTime - start < seconds) {
            yield return endOfFrame;
            for (var i = 0; i < watched.Length; i++) {
                var renderer = watched[i];
                if (renderer == null) {
                    continue;
                }

                var shown = renderer.enabled && renderer.gameObject.activeInHierarchy;
                if (renderer.sprite == last[i] && shown == lastShown[i]) {
                    continue;
                }

                last[i] = renderer.sprite;
                lastShown[i] = shown;
                var sprite = renderer.sprite;
                Log.Info($"{Tag}sprite {Time.unscaledTime - start:0.000} s {renderer.transform.parent?.name}/{renderer.name} " +
                         $"{(shown ? "visible" : "oculto")} = {sprite?.name ?? "-"} ({sprite?.texture.name ?? "-"}) " +
                         $"frame={Time.frameCount}");
            }
        }
    }

    private static IEnumerator WatchTk2d(float seconds, string name) {
        var root = GameObject.Find(name);
        if (root == null) {
            Log.Warn($"{Tag}no existe '{name}'");
            yield break;
        }

        var sprites = root.GetComponentsInChildren<tk2dSprite>(true);
        var last = new string[sprites.Length];
        var lastPosition = new Vector3[sprites.Length];
        var start = Time.unscaledTime;
        var endOfFrame = new WaitForEndOfFrame();
        while (Time.unscaledTime - start < seconds) {
            yield return endOfFrame;
            for (var i = 0; i < sprites.Length; i++) {
                var sprite = sprites[i];
                if (sprite == null) {
                    continue;
                }

                var renderer = sprite.GetComponent<MeshRenderer>();
                var shown = renderer != null && renderer.enabled && sprite.gameObject.activeInHierarchy;
                var animator = sprite.GetComponent<tk2dSpriteAnimator>();
                var clip = animator != null && animator.CurrentClip != null ? animator.CurrentClip.name : "-";
                // Un sprite sin colección (el cadáver aún sin preparar) falla al pedir su cuadro
                string frame;
                try {
                    frame = sprite.CurrentSprite?.name ?? "-";
                } catch (Exception) {
                    frame = "?";
                }

                var now = $"{(shown ? "visible" : "oculto")} {clip}#{(animator != null && animator.CurrentClip != null ? animator.CurrentFrame : -1)} {frame}";
                var position = sprite.transform.position;
                if (now == last[i] && (position - lastPosition[i]).sqrMagnitude < 0.25f) {
                    continue;
                }

                last[i] = now;
                lastPosition[i] = position;
                Log.Info($"{Tag}tk2d {Time.unscaledTime - start:0.000} s {sprite.name} {now} pos=({position.x:0.0}, " +
                         $"{position.y:0.0})");
            }
        }
    }

    /// <summary>Registra cuándo el caballero se vuelve invulnerable y cuándo deja de serlo (orden invulwatch).</summary>
    private static IEnumerator WatchInvulnerable(float seconds) {
        var start = Time.time;
        var last = false;
        while (Time.time - start < seconds) {
            var hero = Knight.Instance;
            var now = hero != null && hero.cState.invulnerable;
            if (now != last) {
                last = now;
                Log.Info($"{Tag}invulnerable={now} a los {Time.time - start:0.00} s");
            }

            yield return null;
        }

        Log.Info($"{Tag}fin de invulwatch");
    }

    private static IEnumerator Burst(string name, int count, float interval) {
        for (var i = 1; i <= count; i++) {
            ScreenCapture.CaptureScreenshot(Path.Combine(Application.persistentDataPath, $"{name}-{i}.png"));
            yield return new WaitForSecondsRealtime(interval);
        }

        Log.Info($"{Tag}ráfaga {name} terminada ({count} capturas)");
    }

    private static IEnumerator PressIn(float delay, string button, float seconds) {
        yield return new WaitForSecondsRealtime(delay);
        InputSimulator.Press(button, seconds);
    }

    private static IEnumerator PressAt(long epochMs, string button, float seconds) {
        while (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < epochMs) {
            yield return null;
        }

        Log.Info($"{Tag}pulsa {button} a las {epochMs}");
        InputSimulator.Press(button, seconds);
    }

    private static IEnumerator Slashes(int count, float interval, string direction) {
        if (direction != null) {
            InputSimulator.Press(direction, count * (interval + 0.08f) + 0.1f);
        }

        for (var i = 0; i < count; i++) {
            InputSimulator.Press("attack", 0.06f);
            yield return new WaitForSecondsRealtime(interval + 0.06f);
        }
    }

    private static IEnumerator FindMoving(float seconds) {
        var hero = Knight.Instance;
        var start = new Dictionary<Transform, (Vector3 Position, float Angle)>();
        foreach (var collider in HKMultiplayer.Util.Compat.FindObjectsByType<Collider2D>(FindObjectsSortMode.None)) {
            var t = collider.transform;
            if (collider.gameObject.scene.buildIndex < 0 || HKMultiplayer.Game.Scene.EnemySync.IsEnemyObject(t) ||
                hero != null && t.IsChildOf(hero.transform) || start.ContainsKey(t)) {
                continue;
            }

            start[t] = (t.position, t.eulerAngles.z);
        }

        yield return new WaitForSeconds(seconds);
        var shown = 0;
        foreach (var pair in start) {
            var t = pair.Key;
            if (t == null) {
                continue;
            }

            var moved = (t.position - pair.Value.Position).magnitude;
            var turned = Mathf.Abs(Mathf.DeltaAngle(t.eulerAngles.z, pair.Value.Angle));
            if (moved < 0.05f && turned < 1f || shown++ >= 40) {
                continue;
            }

            var collider = t.GetComponent<Collider2D>();
            var fsms = string.Join(",", t.GetComponentsInParent<PlayMakerFSM>(true).Select(f => f.gameObject.name + "/" + f.FsmName + ":" + f.ActiveStateName));
            var parts = string.Join(",", t.GetComponents<Component>().Select(c => c.GetType().Name)
                .Where(n => n != "Transform" && !n.StartsWith("PlayMaker", StringComparison.Ordinal)));
            Log.Info($"{Tag}mueve {t.name} padre={(t.parent != null ? t.parent.name : "-")} recorrido={moved:0.0} giro={turned:0} " +
                     $"sólido={(collider != null && !collider.isTrigger ? "sí" : "no")} daño={(t.GetComponent<DamageHero>() != null ? "sí" : "no")} " +
                     $"[{parts}] fsm=[{fsms}]");
        }

        Log.Info($"{Tag}movidos {shown} de {start.Count}");
    }

    private static IEnumerable<string> DescribeArenas() {
        var hero = Knight.Instance;
        foreach (var fsm in HKMultiplayer.Util.Compat.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None)) {
            if (fsm.gameObject.scene.buildIndex < 0 || HKMultiplayer.Game.Scene.EnemySync.IsEnemyObject(fsm.transform) ||
                hero != null && fsm.transform.IsChildOf(hero.transform)) {
                continue;
            }

            bool orders = false, activates = false, random = false, heroTrigger = false, broadcast = false;
            foreach (var state in fsm.FsmStates) {
                foreach (var action in state.Actions) {
                    var name = action.GetType().Name;
                    random |= name.Contains("Random");
                    heroTrigger |= name.StartsWith("Trigger2d", StringComparison.Ordinal) || name.StartsWith("ListenFor", StringComparison.Ordinal) ||
                                   name == "CheckAlertRange" || name == "CheckAlertRangeByName";
                    try {
                        CheckArenaAction(action, ref orders, ref activates, ref broadcast);
                    } catch (Exception) {
                        // Acción con campos vacíos: no dice nada
                    }
                }
            }

            if (!orders && !activates) {
                continue;
            }

            var flags = (orders ? "O" : "") + (activates ? "A" : "") + (random ? "R" : "") + (heroTrigger ? "H" : "") +
                        (broadcast ? "T" : "");
            var shared = HKMultiplayer.Game.Scene.FsmStateSync.IsSharedController(fsm.Fsm) ? "*" : "";
            yield return $"{shared}{fsm.gameObject.name}/{fsm.FsmName} [{flags}] estado={fsm.ActiveStateName}";
        }
    }

    private static void CheckArenaAction(HutongGames.PlayMaker.FsmStateAction action, ref bool orders, ref bool activates,
        ref bool broadcast) {
        switch (action) {
            case HutongGames.PlayMaker.Actions.SendEventByName send:
                var target = send.eventTarget;
                if (target.target == HutongGames.PlayMaker.FsmEventTarget.EventTarget.BroadcastAll) {
                    broadcast = true;
                } else if (target.target is HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObject
                           or HutongGames.PlayMaker.FsmEventTarget.EventTarget.GameObjectFSM) {
                    var receiver = action.Fsm.GetOwnerDefaultTarget(target.gameObject);
                    orders |= receiver != null && HKMultiplayer.Game.Scene.EnemySync.IsEnemyObject(receiver.transform);
                }

                break;
            case HutongGames.PlayMaker.Actions.ActivateGameObject activate:
                var activated = action.Fsm.GetOwnerDefaultTarget(activate.gameObject);
                activates |= activated != null && activated.GetComponentsInChildren<HealthManager>(true).Length > 0;
                break;
            case HutongGames.PlayMaker.Actions.ActivateAllChildren children:
                var parent = children.gameObject.Value;
                activates |= parent != null && parent.GetComponentsInChildren<HealthManager>(true).Length > 0;
                break;
        }
    }

    /// <summary>Guarda en PNG la textura de una colección de sprites y apunta sus colores más frecuentes (orden texdump).</summary>
    private static void TexDump(string collectionName, int[] crop, HKMultiplayer.Game.Features.KnightPalette? palette) {
        var collection = Resources.FindObjectsOfTypeAll<tk2dSpriteCollectionData>()
            .FirstOrDefault(c => c.spriteCollectionName == collectionName);
        var source = collection?.materials?.FirstOrDefault(m => m != null)?.mainTexture;
        if (source == null) {
            Log.Info($"{Tag}texdump: no hay colección {collectionName} con textura");
            return;
        }

        var pixels = HKMultiplayer.Game.Features.AtlasRepair.ReadPixels(source, source.width, source.height);
        if (palette != null) {
            using var original = HKMultiplayer.Game.Features.RawSheet.From(pixels, source.width, source.height);
            using var painted = HKMultiplayer.Game.Features.KnightRecolor.Apply(original, palette.Value, false);
            pixels = painted.ToPixels();
        }

        var copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        copy.SetPixels32(pixels);
        if (crop != null) {
            var part = copy.GetPixels(crop[0], crop[1], crop[2], crop[3]);
            Destroy(copy);
            copy = new Texture2D(crop[2], crop[3], TextureFormat.RGBA32, false);
            copy.SetPixels(part);
            pixels = copy.GetPixels32();
        }
        var counts = new Dictionary<int, int>();
        foreach (var p in pixels) {
            if (p.a < 250) {
                continue;
            }

            var key = (p.r >> 4 << 8) | (p.g >> 4 << 4) | (p.b >> 4);
            counts.TryGetValue(key, out var n);
            counts[key] = n + 1;
        }

        var path = Path.Combine(Application.persistentDataPath, $"texdump-{collectionName.Replace(' ', '_')}.png");
        File.WriteAllBytes(path, copy.EncodeToPNG());
        Log.Info($"{Tag}texdump {collectionName}: {source.width}x{source.height}, {counts.Values.Sum()} opacos, guardada");
        foreach (var pair in counts.OrderByDescending(p => p.Value).Take(40)) {
            Log.Info($"{Tag}color {(pair.Key >> 8) * 17:X2}{((pair.Key >> 4) & 15) * 17:X2}{(pair.Key & 15) * 17:X2} {pair.Value}");
        }

        Destroy(copy);
    }

    /// <summary>
    /// Objetos de las salas cargadas que se ven o chocan (con Renderer o con Collider2D sólido), con si están encendidos y
    /// si su caja está activa, ordenados por ruta. Sin enemigos (ni lo que cuelga de ellos), sin copias ("(Clone)") ni
    /// objetos del mod, del caballero o de los compañeros: lo que es igual en todos los PCs si la sala está igual.
    /// </summary>
    private static List<string> SceneShot() {
        var lines = new List<string>();
        for (var s = 0; s < UnityEngine.SceneManagement.SceneManager.sceneCount; s++) {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(s);
            if (!scene.isLoaded) {
                continue;
            }

            foreach (var root in scene.GetRootGameObjects()) {
                foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
                    var go = t.gameObject;
                    var renderer = go.GetComponent<Renderer>();
                    var collider = go.GetComponent<Collider2D>();
                    var solid = collider != null && !collider.isTrigger;
                    if (renderer == null && !solid || go.name.Contains("(Clone)") || go.name.StartsWith("HKMultiplayer") ||
                        t.GetComponentInParent<HealthManager>(true) != null || t.GetComponentInParent<HeroController>(true) != null ||
                        renderer is ParticleSystemRenderer) {
                        continue;
                    }

                    var path = go.name;
                    for (var p = t.parent; p != null; p = p.parent) {
                        path = p.name + "/" + path;
                    }

                    lines.Add($"{scene.name}:{path}={(go.activeInHierarchy ? 1 : 0)}{(solid ? collider.enabled ? "s" : "n" : "")}");
                }
            }
        }

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private static float ParseFloat(string value) => float.Parse(value, CultureInfo.InvariantCulture);

    /// <summary>Ruta del objeto en la sala (padres separados por "/").</summary>
    internal static string PathOf(Transform transform) {
        var path = transform.name;
        for (var t = transform.parent; t != null; t = t.parent) {
            path = t.name + "/" + path;
        }

        return path;
    }

    /// <summary>Si algún parámetro de texto de la acción (nombre de dato, evento, variable) contiene el texto.</summary>
    private static bool ActionMentions(HutongGames.PlayMaker.FsmStateAction action, string text) {
        foreach (var field in action.GetType().GetFields(System.Reflection.BindingFlags.Public |
                                                         System.Reflection.BindingFlags.Instance)) {
            var value = field.GetValue(action) switch {
                string plain => plain,
                HutongGames.PlayMaker.FsmString fsmString => fsmString.Value,
                _ => null
            };
            if (value != null && value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Valor legible de un parámetro de acción: las variables con nombre se muestran por su nombre.</summary>
    internal static string DescribeValue(object value) {
        switch (value) {
            case null:
                return "null";
            case HutongGames.PlayMaker.NamedVariable { UseVariable: true } named:
                return $"{{{named.Name}}}";
            case HutongGames.PlayMaker.NamedVariable named:
                return named.ToString();
            case HutongGames.PlayMaker.FsmEvent fsmEvent:
                return $"'{fsmEvent.Name}'";
            case HutongGames.PlayMaker.FsmOwnerDefault owner:
                return owner.OwnerOption == HutongGames.PlayMaker.OwnerDefaultOption.UseOwner
                    ? "owner"
                    : DescribeValue(owner.GameObject);
            case HutongGames.PlayMaker.FsmEventTarget target:
                return $"{target.target}:{DescribeValue(target.gameObject)}:{DescribeValue(target.fsmName)}";
            case Array array:
                return "[" + string.Join(",", array.Cast<object>().Select(DescribeValue)) + "]";
            default:
                return value.ToString();
        }
    }

    // =====================================================================================================
    // Mediciones
    // =====================================================================================================

    /// <summary>Memoria administrada creada por segundo (suma de lo que crece el montón en cada frame).</summary>
    private static IEnumerator MeasureAllocations(float seconds) {
        var start = Time.unscaledTime;
        var end = start + seconds;
        long allocated = 0;
        var previous = GC.GetTotalMemory(false);
        yield return null;
        while (Time.unscaledTime < end) {
            var now = GC.GetTotalMemory(false);
            if (now > previous) {
                allocated += now - previous;
            }

            previous = now;
            yield return null;
        }

        Log.Info($"{Tag}memoria creada: {allocated / 1024f / (Time.unscaledTime - start):0} KB/s");
    }

    /// <summary>Tiempo por frame (medio y peor), tirones de más de 50 ms y recolecciones de memoria.</summary>
    private IEnumerator MeasureModCost(float seconds) {
        // Lo de antes de empezar (desde el arranque o desde la medida anterior): así entra también lo que pasó al unirse
        Log.Info($"{Tag}coste del mod hasta ahora: {FrameCost.DescribeAndReset()}");
        StartCoroutine(MeasureFrames(seconds));
        yield return new WaitForSecondsRealtime(seconds);
        Log.Info($"{Tag}coste del mod: {FrameCost.DescribeAndReset()}");
    }

    private static IEnumerator MeasureModAllocations(float seconds) {
        FrameCost.TrackAllocations = true;
        FrameCost.DescribeAndReset();
        yield return new WaitForSecondsRealtime(seconds);
        Log.Info($"{Tag}memoria del mod: {FrameCost.DescribeAndReset()}");
        FrameCost.TrackAllocations = false;
    }

    private static IEnumerator MeasureFrames(float seconds) {
        var end = Time.unscaledTime + seconds;
        int frames = 0, spikes = 0;
        float total = 0f, worst = 0f;
        var collections = GC.CollectionCount(0);
        // Cuándo fue cada tirón (hora del reloj del PC): si otros programas se paran a la vez, es el PC, no el juego
        var when = new StringBuilder();
        yield return null;
        while (Time.unscaledTime < end) {
            var dt = Time.unscaledDeltaTime;
            frames++;
            total += dt;
            worst = Mathf.Max(worst, dt);
            if (dt > 0.05f) {
                spikes++;
                if (spikes <= 30) {
                    when.Append($" {DateTime.Now:HH:mm:ss.f}({dt * 1000f:0})");
                }
            }

            yield return null;
        }

        Log.Info($"{Tag}frames={frames} medio={total / Mathf.Max(1, frames) * 1000f:0.0} ms peor={worst * 1000f:0.0} ms " +
                 $"tirones(>50ms)={spikes} recolecciones={GC.CollectionCount(0) - collections} cuándo:{when}");
    }

    /// <summary>
    /// Suavidad del compañero en pantalla: cuánto se mueve en cada frame. Con un movimiento constante, la desviación
    /// de la velocidad por frame debe ser pequeña y no debe haber pasos hacia atrás.
    /// </summary>
    private static IEnumerator LiftGap(float seconds, string name) {
        var lift = GameObject.Find(name);
        var players = MultiplayerRunner.Instance.Players;
        var id = players.FirstVisibleId();
        if (lift == null) {
            Log.Warn($"{Tag}no existe '{name}'");
            yield break;
        }

        var endOfFrame = new WaitForEndOfFrame();
        var end = Time.unscaledTime + seconds;
        var lastY = lift.transform.position.y;
        var partner = new List<float>();
        var self = new List<float>();
        yield return endOfFrame;
        while (Time.unscaledTime < end) {
            var y = lift.transform.position.y;
            if (Mathf.Abs(y - lastY) > 0.0001f) {
                if (players.TryGetAvatarPosition(id, out var avatar)) {
                    partner.Add(avatar.y - y);
                }

                var hero = Knight.Instance;
                if (hero != null) {
                    self.Add(hero.transform.position.y - y);
                }
            }

            lastY = y;
            yield return endOfFrame;
        }

        // Fuera: frames a más de 0,5 de la altura del caballero propio encima (dónde debería ir)
        var reference = self.Count > 0 ? self.Average() : 0f;
        string Describe(List<float> values) => values.Count == 0 ? "sin datos"
            : $"n={values.Count} min={values.Min():0.00} max={values.Max():0.00} media={values.Average():0.00} " +
              $"fuera={values.Count(v => Mathf.Abs(v - reference) > 0.5f)}";
        Log.Info($"{Tag}liftgap {name}: compañero {Describe(partner)} | propio {Describe(self)}");
    }

    private static IEnumerator Track(float seconds, bool self) {
        var players = MultiplayerRunner.Instance.Players;
        var id = players.FirstVisibleId();

        bool TryGetPosition(out Vector3 position) {
            if (self) {
                var hero = Knight.Instance;
                position = hero != null ? hero.transform.position : default;
                return hero != null;
            }

            return players.TryGetAvatarPosition(id, out position);
        }

        if (!TryGetPosition(out var last)) {
            Log.Warn($"{Tag}no hay compañero en la sala");
            yield break;
        }

        // Se mide al final de cada frame: el avatar ya se movió (LateUpdate) y el paso corresponde a este frame
        var endOfFrame = new WaitForEndOfFrame();
        var end = Time.unscaledTime + seconds;
        var speeds = new List<float>();
        int frames = 0, still = 0, backwards = 0;
        var lastDx = 0f;
        var buffer = self ? null : players.BufferOf(id);
        var beyondStart = buffer?.BeyondNewest ?? 0;
        var snapsStart = buffer?.Snaps ?? 0;
        var stillTimes = new List<string>();
        var startTime = Time.unscaledTime;
        yield return endOfFrame;
        TryGetPosition(out last);
        while (Time.unscaledTime < end && TryGetPosition(out var now)) {
            var dt = Time.unscaledDeltaTime;
            var dx = now.x - last.x;
            var step = Vector2.Distance(now, last);
            last = now;
            frames++;
            if (step < 0.0001f) {
                still++;
                if (stillTimes.Count < 40) {
                    stillTimes.Add((Time.unscaledTime - startTime).ToString("0.000", CultureInfo.InvariantCulture));
                }
            } else if (dt > 0f) {
                speeds.Add(step / dt);
                if (lastDx != 0f && Mathf.Sign(dx) != Mathf.Sign(lastDx) && Mathf.Abs(dx) > 0.001f) {
                    backwards++;
                }
            }

            if (Mathf.Abs(dx) > 0.001f) {
                lastDx = dx;
            }

            yield return endOfFrame;
        }

        var mean = speeds.Count > 0 ? speeds.Average() : 0f;
        var deviation = speeds.Count > 0 ? Mathf.Sqrt(speeds.Average(s => (s - mean) * (s - mean))) : 0f;
        Log.Info($"{Tag}{(self ? "propio" : "compañero")}: frames={frames} quietos={still} velocidad media={mean:0.00} u/s " +
                 $"desviación={deviation:0.00} ({(mean > 0 ? deviation / mean * 100 : 0):0}%) cambios de sentido={backwards}" +
                 (buffer != null ? $" más allá del último={buffer.BeyondNewest - beyondStart} saltos={buffer.Snaps - snapsStart}" : "") +
                 $" quietos en t=[{string.Join(" ", stillTimes)}]");
    }
}

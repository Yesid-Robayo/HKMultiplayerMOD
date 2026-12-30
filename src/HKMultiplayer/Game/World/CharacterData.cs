using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HKMultiplayer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HKMultiplayer.Game.World;

/// <summary>
/// Lo que es de cada jugador dentro de un mundo coop: su estado (vida, alma, banco, sombra), sus <b>habilidades</b>
/// (movimiento, hechizos, aguijón onírico) y su <b>inventario</b> (máscaras y vasijas, aguijón y artes, amuletos,
/// llaves, reliquias, mapas, esencia, compras), además de los objetos de las salas que recoge cada uno por su cuenta
/// (objetos brillantes, fragmentos, cofres, orbes de sueño...). Lo demás es del mundo y se comparte: jefes, puertas,
/// palancas, paredes, personajes y salas visitadas.
/// </summary>
internal static class CharacterData {
    /// <summary>Propiedad del JSON del personaje con sus objetos de sala individuales.</summary>
    private const string SceneItemsProperty = "_sceneItems";

    /// <summary>Lo que ya recibió en un mundo de ItemChanger (<see cref="ItemChangerSync"/>).</summary>
    private const string FoundItemsProperty = "_foundItems";

    public static JArray FoundItems(JObject character) => character?[FoundItemsProperty] as JArray;

    /// <summary>Apunta en el personaje lo que ya recibió (nada si es null).</summary>
    public static void SetFoundItems(JObject character, JArray items) {
        if (items != null) {
            character[FoundItemsProperty] = items;
        }
    }

    /// <summary>Máximo de objetos de sala individuales aceptados de otro PC.</summary>
    private const int MaxSceneItems = 4000;

    /// <summary>Propiedad del JSON del personaje con su propio mapa (ver <see cref="MapLists"/>).</summary>
    private const string MapProperty = "_map";

    /// <summary>
    /// Marca de los personajes que ya guardan sus propios fantasmas de esencia (desde la 0.37.0). Hasta entonces el
    /// fantasma era del mundo: a un personaje sin la marca se le dejan los del mundo, para que quien ya se llevó la
    /// esencia no lo vea otra vez y la cobre dos veces.
    /// </summary>
    private const string OwnGhostsProperty = "_ownGhosts";

    /// <summary>Principio del nombre de los fantasmas que dan esencia con el aguijón onírico (FSM <c>ghost_npc_death</c>).</summary>
    private const string GhostPrefix = "Ghost NPC";

    /// <summary>Máximo de salas por lista del mapa aceptadas de otro PC (el juego tiene unas 480).</summary>
    private const int MaxMapScenes = 2000;

    /// <summary>
    /// Listas del mapa: las salas visitadas y las ya dibujadas (con la pluma, al descansar). Con el mapa compartido (por
    /// defecto) son del mundo; si el host lo desactiva, de cada jugador (issue #8). El personaje guarda siempre las suyas
    /// para que al dejar de compartirlo cada uno conserve lo que llevaba.
    /// </summary>
    public static readonly string[] MapLists = { "scenesVisited", "scenesMapped" };

    private static IEnumerable<string> Numbered(string prefix, int from, int to) =>
        Enumerable.Range(from, to - from + 1).Select(i => prefix + i);

    /// <summary>
    /// Habilidades: cada uno consigue las suyas, como en el juego. Lo que da una habilidad (el objeto brillante de la Capa
    /// de Polilla, el chamán de los hechizos, el sueño del aguijón onírico) mira si este jugador ya la tiene; siendo del
    /// mundo, al segundo le llegaba puesta y el juego le quitaba el objeto y su escena.
    /// </summary>
    private static readonly string[] AbilityFields = {
        "hasDash", "canDash", "canBackDash", "hasShadowDash", "canShadowDash", "hasWalljump", "canWallJump",
        "hasDoubleJump", "hasSuperDash", "canSuperDash", "hasAcidArmour", "hasKingsBrand", "hasDreamNail",
        "dreamNailUpgraded", "hasDreamGate", "hasSpell", "fireballLevel", "quakeLevel", "screamLevel"
    };

    /// <summary>
    /// Campos que fueron del mundo hasta la 0.25.0 y son de cada personaje desde la 0.26.0 (ver <see cref="WasShared"/>):
    /// - <c>maxMP</c>: el juego lo pone a 66 o 99 en cada ganancia de alma según la sombra de ese jugador (33 con alma
    ///   atada): compartido, los dos PCs se lo pisaban y el coste de revivir (que no pasa de <c>maxMP</c>) usaba el del otro.
    /// - <c>blockerHits</c>: lo que aguanta Baldur Shell; los bloqueos de uno rompían el escudo del otro.
    /// - <c>bankerTheft</c>, <c>bankerTheftCheck</c>: el robo de Millibelle depende del saldo, que es de cada uno.
    /// - Dios Hogar: estatuas del Salón (<c>statueState*</c>), puertas de los Panteones (<c>bossDoorStateTier*</c>) y la
    ///   estatua elegida. Son structs y texto, que <see cref="SharedProgress"/> no comparte: lo que completaba un invitado
    ///   se perdía.
    /// </summary>
    private static readonly string[] SharedUntil026 = new[] {
            "maxMP", "blockerHits", "bankerTheft", "bankerTheftCheck", "currentBossStatueCompletionKey"
        }
        .Concat(Numbered("bossDoorStateTier", 1, 5))
        .Concat(new[] { "statueStateGruzMother", "statueStateVengefly", "statueStateBroodingMawlek", "statueStateFalseKnight", "statueStateFailedChampion", "statueStateHornet1", "statueStateHornet2", "statueStateMegaMossCharger", "statueStateMantisLords", "statueStateOblobbles", "statueStateGreyPrince", "statueStateBrokenVessel", "statueStateLostKin", "statueStateNosk", "statueStateFlukemarm", "statueStateCollector", "statueStateWatcherKnights", "statueStateSoulMaster", "statueStateSoulTyrant", "statueStateGodTamer", "statueStateCrystalGuardian1", "statueStateCrystalGuardian2", "statueStateUumuu", "statueStateDungDefender", "statueStateWhiteDefender", "statueStateHiveKnight", "statueStateTraitorLord", "statueStateGrimm", "statueStateNightmareGrimm", "statueStateHollowKnight", "statueStateElderHu", "statueStateGalien", "statueStateMarkoth", "statueStateMarmu", "statueStateNoEyes", "statueStateXero", "statueStateGorb", "statueStateRadiance", "statueStateSly", "statueStateNailmasters", "statueStateMageKnight", "statueStatePaintmaster", "statueStateZote", "statueStateNoskHornet", "statueStateMantisLordsExtra" })
        .ToArray();

    /// <summary>
    /// Campos que fueron del mundo hasta la 0.29.0 y son de cada personaje desde la 0.30.0 (ver <see cref="WasShared"/>):
    /// - <c>dreamerScene1</c>: la escena del sueño de los Soñadores al conseguir la Capa de Polilla (`Fungus1_04`). La
    ///   Capa es de cada uno; siendo del mundo, la veía solo el primero que la conseguía y a los demás ya no les salía.
    /// </summary>
    private static readonly string[] SharedUntil029 = { "dreamerScene1" };

    /// <summary>
    /// Campos que fueron del mundo hasta la 0.52.1 y son de cada personaje desde la 0.52.2 (ver <see cref="WasShared"/>):
    /// - <c>shaman</c>: por dónde va la misión de la chamana del Montículo Ancestral, la que da Espíritu Vengativo. El
    ///   hechizo (<c>fireballLevel</c>) es de cada uno, pero la chamana decide con este campo si lo invoca o si ya lo dio:
    ///   siendo del mundo, en cuanto uno lo recogía los demás oían «ya te lo di» y se quedaban sin él. Los personajes que
    ///   ya lo tienen mal los repara <see cref="Features.ShamanQuestRepair"/>.
    /// </summary>
    private static readonly string[] SharedUntil052 = { "shaman" };

    /// <summary>
    /// Por dónde va cada conversación con los personajes (desde la 0.30.0): lo que ya le contaron a uno no se lo saltan al
    /// otro. Siendo del mundo, el primero que hablaba con Zote oía su historia y al siguiente le decía "¿por qué me sigues
    /// molestando?". Solo los que eligen qué dice el personaje (y el aviso, el alfiler del mapa o la presentación de su
    /// tienda para este jugador): los que deciden si está en la sala, si se va o si abre algo siguen siendo del mundo
    /// (<c>zoteLeftCity</c>, <c>clothLeftTown</c>, <c>corn_*</c>, <c>nymmSpoken</c>...), o cada PC lo vería en un sitio.
    /// No están en <see cref="WasShared"/>: un personaje guardado antes empieza sin ellos y vuelve a oír cada conversación.
    /// </summary>
    private static readonly string[] DialogueFields = {
        // Solo eligen qué dice
        "elderbugHistory1", "elderbugHistory2", "elderbugSpeechSly", "elderbugSpeechStation", "elderbugSpeechEggTemple",
        "elderbugSpeechMapShop", "elderbugSpeechBretta", "elderbugSpeechJiji", "elderbugSpeechMinesLift",
        "elderbugSpeechKingsPass", "elderbugSpeechInfectedCrossroads", "elderbugSpeechFinalBossDoor",
        "elderbugRequestedFlower", "elderbugNymmConvo", "elderbugTroupeLeftConvo", "elderbugBrettaLeft", "zote",
        "zotePrecept", "zoteSpokenColosseum", "zoteTownConvo", "slyConvoNailArt", "slyConvoMapper", "slyConvoNailHoned",
        "slyConvoGrimm", "slyNymmConvo", "iseldaConvo1", "iseldaConvoGrimm", "iseldaCorniferHomeConvo",
        "iseldaNymmConvo", "metCornifer", "corniferIntroduced", "metQuirrel", "quirrelEggTemple", "quirrelSlugShrine",
        "quirrelRuins", "quirrelMines", "metCloth", "tisoShieldConvo", "metMiner", "miner", "minerEarly", "queenTalk1",
        "queenTalk2", "queenHornet", "queenDung1", "queenDung2", "queenConvo_grimm1", "queenConvo_grimm2",
        "givenWhiteLadyFlower", "jijiShadeOffered", "jijiGrimmConvo", "salubraConvoCombo", "salubraConvoOvercharm",
        "salubraConvoTruth", "legEaterConvo1", "legEaterConvo2", "legEaterConvo3", "legEaterBoughtConvo",
        "legEaterGoldConvo", "legEaterInfectedCrossroadConvo", "legEaterDungConvo", "legEaterBrokenConvo",
        "refusedLegEater", "marmConvo1", "marmConvo2", "marmConvo3", "marmConvoNailsmith", "bankerDeclined",
        "bankerSpaMet", "metNailmasterMato", "metNailmasterSheo", "metNailmasterOro", "matoConvoSly", "matoConvoOro",
        "matoConvoSheo", "oroConvoSly", "oroConvoMato", "oroConvoSheo", "sheoConvoSly", "sheoConvoMato", "sheoConvoOro",
        "sheoConvoNailsmith", "midwifeMet", "midwifeConvo1", "midwifeConvo2", "midwifeWeaverlingConvo", "bigCatMeet",
        "bigCatTalk1", "bigCatTalk2", "bigCatTalk3", "bigCatShadeConvo", "bigCatKingsBrandConvo", "bigCatHitTailConvo",
        "mossCultist", "metGiraffe", "metEmilitia", "emilitiaKingsBrandConvo", "givenEmilitiaFlower",
        "godseekerWaterwaysSpoken1", "godseekerWaterwaysSpoken2", "godseekerWaterwaysSpoken3", "dungDefenderConvo1",
        "dungDefenderConvo2", "dungDefenderConvo3", "dungDefenderCharmConvo", "dungDefenderIsmaConvo",
        "dungDefenderAwakeConvo", "maskmakerMet", "maskmakerConvo1", "maskmakerConvo2", "maskmakerUnmasked1",
        "maskmakerUnmasked2", "maskmakerShadowDash", "maskmakerKingsBrand", "metBrum", "metDivine", "divineEatenConvos",
        "nymmCharmConvo", "nymmFinalConvo", "metStag", "stagConvoTram", "stagConvoTiso", "stagRemember1",
        "stagRemember2", "stagRemember3", "stagHopeConvo", "stagEggInspected", "shamanScreamConvo", "shamanQuakeConvo",
        "shamanFireball2Convo", "shamanScream2Convo", "shamanQuake2Convo", "jinnConvo1", "jinnConvo2", "jinnConvo3",
        "jinnConvoKingBrand", "jinnConvoShadeCharm", "tukMet", "metXun", "xunFailedConvo1", "xunFailedConvo2",
        "littleFoolMet", "dreamMothConvo1", "dreamNailConvo", "bossDoorEntranceTextSeen",
        // Además, el aviso para hablar, el alfiler del mapa o la presentación de la tienda de este jugador (y el
        // fragmento del Alma del Rey de la Dama Blanca, que ya es de cada uno)
        "metElderbug", "elderbug", "elderbugConvoGrimm", "metIselda", "metSlyShop", "metRelicDealerShop", "metCharmSlug",
        "metBanker", "metLegEater", "metNailsmith", "metJinn", "metMoth", "ignoredMoth", "jijiMet", "metQueen",
        "metHunter", "bigCatHitTail", "ranAway", "eggTempleVisited"
    };

    /// <summary>
    /// De <see cref="DialogueFields"/>, lo que NO cuenta como oído para quien vio la conversación de un compañero
    /// (<see cref="Features.PartnerConversations"/>): las elecciones de cada uno (no pagar al Comepiernas, rechazar el
    /// banco, ignorar a la Vidente, huir de la Bestia, pegarle en la cola), lo que el personaje comenta de algo propio de
    /// quien habla (un hechizo, el Ala de Sombra, la Marca del Rey, un amuleto, la sombra, el aguijón afilado, las monedas
    /// comidas por la Divina) y los avisos de tienda o del mapa. Esas conversaciones las tiene cada uno cuando le toca.
    /// </summary>
    private static readonly HashSet<string> NotHeardByWatchers = new() {
        "refusedLegEater", "bankerDeclined", "ignoredMoth", "ranAway", "bigCatHitTail", "bigCatHitTailConvo",
        "legEaterBoughtConvo", "legEaterGoldConvo", "jijiShadeOffered", "bigCatShadeConvo", "bigCatKingsBrandConvo",
        "shamanScreamConvo", "shamanQuakeConvo", "shamanFireball2Convo", "shamanScream2Convo", "shamanQuake2Convo",
        "maskmakerShadowDash", "maskmakerKingsBrand", "jinnConvoKingBrand", "jinnConvoShadeCharm",
        "emilitiaKingsBrandConvo", "dungDefenderCharmConvo", "nymmCharmConvo", "salubraConvoCombo", "salubraConvoOvercharm",
        "slyConvoNailArt", "slyConvoNailHoned", "dreamNailConvo", "divineEatenConvos", "metSlyShop", "metRelicDealerShop",
        "metCharmSlug", "metBanker", "metIselda", "metLegEater", "metNailsmith", "metJinn", "eggTempleVisited"
    };

    /// <summary>
    /// Campos de conversación (sí/no y contadores) que pasan a quien vio la conversación de un compañero en su sala: el
    /// personaje no se la repite (ver <see cref="Features.PartnerConversations"/>).
    /// </summary>
    public static readonly HashSet<string> HeardByWatchers =
        new(DialogueFields.Where(name => !NotHeardByWatchers.Contains(name)));

    /// <summary>
    /// Lo que el juego pone en cada PC a partir de un dato de ese jugador y que, por eso, sigue siendo de cada uno: lo
    /// calcula <c>GameManager.TimePasses</c> al cambiar de sala (godseekerSpokenAwake → nailsmithCorpseAppeared, con el
    /// Forjaguijones de cada uno; finalGrubRewardCollected → fatGrubKing, porque el padre de las larvas engordado ya no da
    /// recompensas y cada uno cobra las suyas) y lo que cuenta las hazañas de cada uno en la habitación de Bretta
    /// (<c>brettaState</c>: el Golpe Desolador y los Soñadores suman uno, y del mundo sumaban uno por cada jugador).
    /// Están en <see cref="WasShared"/>: un personaje guardado antes se queda con lo del mundo.
    /// </summary>
    private static readonly string[] NpcPresenceFields = {
        "godseekerSpokenAwake", "nailsmithCorpseAppeared", "fatGrubKing",
        "brettaSeenBench", "brettaSeenBed", "brettaSeenBenchDiary", "brettaSeenBedDiary", "brettaState"
    };

    /// <summary>
    /// Fueron de cada jugador de la 0.30.0 a la 0.48.0 y son del mundo desde la 0.49.0: un solo mundo, como en el juego.
    /// Rescatar a Bretta o a Sly, que Quirrel, Cloth, Tiso, Zote, Cornifer o Hornet cambien de sitio o se vayan, y entregar
    /// la Flor delicada pasa una vez y para todos. Antes cada uno tenía que repetirlo y veía el mundo distinto al de su
    /// compañero (Sly en la tienda para uno y perdido en el Cruce para el otro). Lo que cuentan los personajes se ve en la
    /// sala aunque no sea uno quien habla (<see cref="Features.PartnerConversations"/>), así que nadie se pierde la
    /// conversación. Las recompensas siguen siendo de cada uno (la de la Flor la da Xun a cada jugador:
    /// <c>xunRewardGiven</c>), igual que las compras y las mejoras: el Forjaguijones sigue siendo de cada uno, porque si
    /// se fuera para todos los demás se quedarían sin sus mejoras.
    /// <para>
    /// Al unirse un personaje guardado con una versión anterior, lo que él ya había hecho pasa al mundo
    /// (<see cref="MergeWorldProgressInto"/>): Sly no vuelve a perderse para quien ya lo rescató.
    /// </para>
    /// </summary>
    private static readonly string[] WorldSince049 = {
        "brettaRescued", "slyRescued", "zoteSpokenCity", "zoteLeftCity",
        "quirrelLeftStation", "quirrelLeftEggTemple", "quirrelMantisEncountered", "quirrelCityEncountered",
        "quirrelCityLeft", "quirrelMinesEncountered", "quirrelMinesLeft", "quirrelSpaReady", "quirrelSpaEncountered",
        "quirrelEpilogueCompleted", "sawWoundedQuirrel", "clothLeftTown", "clothEncounteredQueensGarden",
        "clothGhostSpoken", "tisoEncounteredTown", "tisoEncounteredBench", "tisoEncounteredLake", "marmOutsideConvo",
        "spaBugsEncountered", "hornetAbyssEncounter", "hornetDenEncounter", "scaredFlukeHermitEncountered",
        "scaredFlukeHermitReturned", "xunFlowerGiven", "extraFlowerAppear",
        "corn_crossroadsEncountered", "corn_crossroadsLeft", "corn_greenpathEncountered", "corn_greenpathLeft",
        "corn_fogCanyonEncountered", "corn_fogCanyonLeft", "corn_fungalWastesEncountered", "corn_fungalWastesLeft",
        "corn_cityEncountered", "corn_cityLeft", "corn_waterwaysEncountered", "corn_waterwaysLeft",
        "corn_minesEncountered", "corn_minesLeft", "corn_cliffsEncountered", "corn_cliffsLeft",
        "corn_deepnestEncountered", "corn_deepnestLeft", "corn_deepnestMet1", "corn_deepnestMet2",
        "corn_outskirtsEncountered", "corn_outskirtsLeft", "corn_royalGardensEncountered", "corn_royalGardensLeft",
        "corn_abyssEncountered", "corn_abyssLeft"
    };

    /// <summary>
    /// Fueron de cada jugador hasta la 0.53.1 y son del mundo desde la 0.53.2: las pruebas del Coliseo de los Tontos que
    /// se pagaron al Pequeño Tonto. Las paga uno y quedan abiertas para todos, como un peaje; antes al compañero el cartel le
    /// seguía cerrado y el Pequeño Tonto le volvía a cobrar. Ganarlas (y su recompensa) sigue siendo de cada uno. Lo que un
    /// personaje ya había pagado pasa al mundo al unirse (<see cref="MergeWorldProgressInto"/>).
    /// </summary>
    private static readonly string[] WorldSince0532 = { "colosseumBronzeOpened", "colosseumSilverOpened", "colosseumGoldOpened" };

    /// <summary>Campos de <see cref="PlayerData"/> que son del personaje.</summary>
    private static readonly string[] FieldNames = new[] {
            "playTime",
            // Estado del momento: vida y alma actuales, geo
            "health", "maxHealth", "healthBlue", "joniHealthBlue", "damagedBlue", "prevHealth",
            "MPCharge", "MPReserve", "focusMP_amount", "soulLimited", "geo", "geoPool",
            // Banco y reaparición
            "atBench", "respawnScene", "mapZone", "respawnMarkerName", "respawnType", "respawnFacingRight",
            "hazardRespawnLocation", "hazardRespawnFacingRight", "nextScene",
            // Sombra
            "shadeScene", "shadeMapZone", "shadePositionX", "shadePositionY", "shadeHealth", "shadeMP",
            "shadeFireballLevel", "shadeQuakeLevel", "shadeScreamLevel", "shadeSpecialType", "shadeMapPos",
            // Portal de sueño y vuelta de sueños/jefes
            "dreamGateScene", "dreamGateX", "dreamGateY", "dreamgateMapPos", "dreamReturnScene", "bossReturnEntryGate",
            // Interfaz
            "currentInvPane", "currentArea", "environmentType", "previousDarkness", "disablePause", "isInvincible",
            "gMap_doorX", "gMap_doorY", "gMap_doorScene", "gMap_doorMapZone", "gMap_doorOriginOffsetX",
            "gMap_doorOriginOffsetY", "gMap_doorSceneWidth", "gMap_doorSceneHeight",

            // ---- Inventario ----
            // Máscaras y vasijas
            "maxHealthBase", "heartPieces", "heartPieceCollected", "heartPieceMax", "MPReserveMax",
            "vesselFragments", "vesselFragmentCollected", "vesselFragmentMax", "vesselFragStagNest",
            // Aguijón y artes del aguijón
            "nailDamage", "nailSmithUpgrades", "honedNail", "nailsmithCliff",
            // Lo que pasa con el Forjaguijones tras la última mejora (perdonarlo o matarlo, y luego en la cabaña de Sheo):
            // las mejoras son de cada uno, así que también él. Si fuera del mundo, en cuanto uno lo perdonaba se iba y el
            // otro se quedaba sin sus mejoras
            "nailsmithSpared", "nailsmithKilled", "nailsmithKillSpeech", "nailsmithSheo", "nailsmithConvoArt",
            "hasNailArt", "hasCyclone", "hasDashSlash", "hasUpwardSlash", "hasAllNailArts",
            // Esencia y recompensas del sueño
            "dreamOrbs", "dreamOrbsSpent", "dreamReward5b", "completedRGDreamPlant", "mothDeparted",
            "scenesEncounteredDreamPlantC", "falseKnightOrbsCollected", "mageLordOrbsCollected",
            "infectedKnightOrbsCollected", "whiteDefenderOrbsCollected", "greyPrinceOrbsCollected",
            // Llaves y objetos
            "hasLantern", "hasTramPass", "hasQuill", "hasCityKey", "hasSlykey", "gaveSlykey", "hasWhiteKey",
            "usedWhiteKey", "hasWaterwaysKey", "hasSpaKey", "hasLoveKey", "hasXunFlower", "xunRewardGiven",
            "simpleKeys", "rancidEggs", "ore", "gotLurkerKey", "gotQueenFragment", "gotKingFragment",
            "hasHuntersMark", "hunterRewardOffered", "huntersMarkOffered",
            // Reliquias y ventas
            "foundGhostCoin", "jinnEggsSold", "tukEggPrice", "tukDungEgg", "paidLegEater",
            // Compras y muescas
            "slySimpleKey", "slyRancidEgg", "gotSlyCharm", "salubraBlessing", "bankerAccountPurchased",
            "bankerBalance", "notchShroomOgres", "notchFogCanyon", "gotGrimmNotch", "fountainGeo",
            "fountainVesselSummoned", "metGrimm",
            // Amuletos
            "charmSlots", "charmSlotsFilled", "hasCharm", "charmBenchMsg", "charmsOwned", "canOvercharm", "overcharmed",
            "equippedCharms", "fragileHealth_unbreakable", "fragileGreed_unbreakable", "fragileStrength_unbreakable",
            "royalCharmState", "gotShadeCharm", "gaveFragileHeart", "gaveFragileGreed", "gaveFragileStrength",
            "pooedFragileHeart", "pooedFragileGreed", "pooedFragileStrength",
            // Flor delicada y llave del Menderbug: van con quien las lleva (entregarla, xunFlowerGiven, es del mundo:
            // ver WorldSince049)
            "hasMenderKey", "xunFlowerBroken", "xunFlowerBrokeTimes", "elderbugGaveFlower",
            // Recompensas de larvas y coliseo (abrir cada prueba es del mundo: ver WorldSince0532)
            "grubRewards", "finalGrubRewardCollected", "seenColosseumTitle", "colosseumBronzeCompleted",
            "colosseumSilverCompleted", "colosseumGoldCompleted",
            // Mapas, alfileres y marcadores
            "hasMap", "mapDirtmouth", "mapCrossroads", "mapGreenpath", "mapFogCanyon", "mapRoyalGardens",
            "mapFungalWastes", "mapCity", "mapWaterways", "mapMines", "mapDeepnest", "mapCliffs", "mapOutskirts",
            "mapRestingGrounds", "mapAbyss", "hasPin", "hasPinBench", "hasPinCocoon", "hasPinDreamPlant",
            "hasPinGuardian", "hasPinBlackEgg", "hasPinShop", "hasPinSpa", "hasPinStag", "hasPinTram", "hasPinGhost",
            "hasPinGrub", "hasMarker", "hasMarker_r", "hasMarker_b", "hasMarker_y", "hasMarker_w", "spareMarkers_r",
            "spareMarkers_b", "spareMarkers_y", "spareMarkers_w", "placedMarkers_r", "placedMarkers_b",
            "placedMarkers_y", "placedMarkers_w"
        }
        .Concat(AbilityFields)
        .Concat(SharedUntil026)
        .Concat(SharedUntil029)
        .Concat(SharedUntil052)
        .Concat(DialogueFields)
        .Concat(NpcPresenceFields)
        .Concat(Numbered("equippedCharm_", 1, 40))
        .Concat(Numbered("gotCharm_", 1, 40))
        .Concat(Numbered("newCharm_", 1, 40))
        // Coste de cada amuleto (el Corazón del Vacío deja el del Alma Real a 0) y amuletos frágiles rotos al morir
        .Concat(Numbered("charmCost_", 1, 40))
        .Concat(Numbered("brokenCharm_", 23, 25))
        .Concat(Numbered("dreamReward", 1, 9))
        .Concat(Numbered("trinket", 1, 4)).Concat(Numbered("foundTrinket", 1, 4))
        .Concat(Numbered("noTrinket", 1, 4)).Concat(Numbered("soldTrinket", 1, 4))
        .Concat(Numbered("slyShellFrag", 1, 4)).Concat(Numbered("slyVesselFrag", 1, 4))
        .Concat(Numbered("slyNotch", 1, 2))
        .Concat(Numbered("salubraNotch", 1, 4))
        .ToArray();

    /// <summary>
    /// Objetos de sala que recoge cada jugador por su cuenta (por el principio de su nombre en el juego): lo que
    /// recoge uno no desaparece para el otro. También los avisos de tutorial, que cada uno ve una vez. Los cofres no:
    /// abrirlos es del mundo (el otro lo ve abrirse, o ya abierto), pero lo que sueltan sí es de cada uno (el objeto
    /// queda en el suelo para el otro hasta que lo recoja; el geo le cae si estaba en la sala).
    /// </summary>
    private static readonly string[] IndividualItemPrefixes = {
        "Shiny", "Heart Piece", "Vessel Fragment", "Dream Plant", "Egg Sac",
        "Reward", "Reminder", "Interact Reminder", "Death Respawn Trigger", "Initial Fall Impact", "Force Hard Landing",
        "Secret Sound Region", "Poo ", GhostPrefix
    };

    /// <summary>
    /// Campos que fueron del mundo (las habilidades hasta la 0.23.0, y los de SharedUntil026, SharedUntil029 y
    /// SharedUntil052): un personaje guardado sin ellos se queda con los del mundo (lo que ya tenía, porque se compartía) y
    /// no con los de una partida nueva.
    /// </summary>
    private static readonly HashSet<string> WasShared =
        new(AbilityFields.Concat(SharedUntil026).Concat(SharedUntil029).Concat(SharedUntil052).Concat(NpcPresenceFields));

    /// <summary>Campos que se toman del host para un personaje nuevo: empieza donde reaparece el host.</summary>
    private static readonly string[] FromHostForNew = {
        "respawnScene", "mapZone", "respawnMarkerName", "respawnType", "respawnFacingRight", "nextScene",
        "currentArea", "environmentType"
    };

    private static readonly Dictionary<string, FieldInfo> Fields = BuildFields();

    private static JsonSerializer Serializer => JsonSerializer.Create(WorldStore.NetworkSettings);

    private static Dictionary<string, FieldInfo> BuildFields() {
        var fields = new Dictionary<string, FieldInfo>();
        foreach (var name in FieldNames) {
            var field = typeof(PlayerData).GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field == null) {
                Log.Warn($"PlayerData no tiene el campo {name} (se ignora)");
                continue;
            }

            fields[name] = field;
        }

        return fields;
    }

    /// <summary>Si un campo es del personaje (no se comparte).</summary>
    public static bool IsCharacterField(string name) => Fields.ContainsKey(name);

    /// <summary>Si un objeto de sala lo recoge cada jugador por su cuenta (no se comparte).</summary>
    public static bool IsIndividualItem(string id) {
        if (string.IsNullOrEmpty(id)) {
            return false;
        }

        foreach (var prefix in IndividualItemPrefixes) {
            if (id.StartsWith(prefix, StringComparison.Ordinal)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>Saca los datos del personaje de una partida (campos e objetos de sala individuales).</summary>
    public static JObject Extract(PlayerData playerData, SceneData sceneData) {
        var data = new JObject();
        var serializer = Serializer;
        foreach (var pair in Fields) {
            data[pair.Key] = JToken.FromObject(pair.Value.GetValue(playerData) ?? JValue.CreateNull(), serializer);
        }

        var items = new JArray();
        if (sceneData != null) {
            foreach (var item in sceneData.persistentBoolItems) {
                if (IsIndividualItem(item.id) && !item.semiPersistent) {
                    items.Add(ItemJson(item.sceneName, item.id, item.activated));
                }
            }
        }

        data[SceneItemsProperty] = items;
        data[OwnGhostsProperty] = true;
        var map = new JObject();
        foreach (var name in MapLists) {
            map[name] = new JArray(ReadList(playerData, name).Cast<object>().ToArray());
        }

        data[MapProperty] = map;
        return data;
    }

    private static List<string> ReadList(PlayerData playerData, string name) =>
        typeof(PlayerData).GetField(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(playerData) as List<string> ??
        new List<string>();

    /// <summary>Salas válidas de una lista del mapa recibida (texto corto, sin repetir, con límite).</summary>
    private static JArray CleanMapList(JToken token) {
        var clean = new JArray();
        if (token is not JArray list) {
            return clean;
        }

        var seen = new HashSet<string>();
        foreach (var entry in list.Take(MaxMapScenes)) {
            if (entry.Type == JTokenType.String && (string) entry is { Length: > 0 and <= 128 } scene && seen.Add(scene)) {
                clean.Add(scene);
            }
        }

        return clean;
    }

    /// <summary>
    /// Con el mapa compartido, el host junta en su partida las salas del mapa que el personaje que entra tenía y el mundo
    /// no (las exploró con el mapa de cada uno). La comparación del progreso compartido las envía después a todos.
    /// Devuelve cuántas añadió.
    /// </summary>
    public static int MergeMapInto(PlayerData playerData, JObject character) {
        if (character?[MapProperty] is not JObject map) {
            return 0;
        }

        var added = 0;
        foreach (var name in MapLists) {
            var list = ReadList(playerData, name);
            foreach (var scene in CleanMapList(map[name])) {
                var value = (string) scene;
                if (!list.Contains(value)) {
                    list.Add(value);
                    added++;
                }
            }
        }

        return added;
    }

    /// <summary>
    /// El host pasa a su partida (el mundo) lo que el personaje que entra ya había hecho de <see cref="WorldSince049"/> y
    /// <see cref="WorldSince0532"/> cuando era suyo: un rescate, un personaje que ya se fue o una prueba pagada no vuelve
    /// atrás. Solo suma (lo hecho por cualquiera queda hecho); la comparación del progreso compartido lo envía después a
    /// todos. Devuelve cuántos puso.
    /// </summary>
    public static int MergeWorldProgressInto(PlayerData playerData, JObject character) {
        if (character == null || playerData == null) {
            return 0;
        }

        var added = 0;
        foreach (var name in WorldSince049.Concat(WorldSince0532)) {
            if (character[name] is not JValue { Type: JTokenType.Boolean } value || !(bool) value) {
                continue;
            }

            var field = typeof(PlayerData).GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field == null || field.FieldType != typeof(bool) || (bool) field.GetValue(playerData)) {
                continue;
            }

            field.SetValue(playerData, true);
            added++;
        }

        return added;
    }

    /// <summary>
    /// Personaje nuevo para este mundo: inventario y estado de una partida nueva, con la vida llena y empezando donde
    /// reaparece el host.
    /// </summary>
    public static JObject CreateNew(PlayerData host) {
        var fresh = (PlayerData) Activator.CreateInstance(typeof(PlayerData), true);
        fresh.Reset();
        // En un mundo de Buscador de Dioses se empieza con lo que da ese modo (habilidades, amuletos, aguijón...), como el host
        if (host != null && host.bossRushMode) {
            fresh.AddGGPlayerDataOverrides();
        }

        var data = Extract(fresh, null);
        var serializer = Serializer;
        foreach (var name in FromHostForNew) {
            if (Fields.TryGetValue(name, out var field)) {
                data[name] = JToken.FromObject(field.GetValue(host) ?? JValue.CreateNull(), serializer);
            }
        }

        data["health"] = fresh.maxHealthBase;
        data["maxHealth"] = fresh.maxHealthBase;
        return data;
    }

    /// <summary>
    /// Deja solo lo válido de un personaje recibido de otro PC: campos conocidos con su tipo y objetos de sala
    /// individuales (con límites). Lo demás se descarta.
    /// </summary>
    public static JObject Sanitize(JObject character) {
        var clean = new JObject();
        ApplyFields(clean, character);
        var items = new JArray();
        if (character[SceneItemsProperty] is JArray received) {
            foreach (var token in received.Take(MaxSceneItems)) {
                if (token is not JObject item) {
                    continue;
                }

                var scene = (string) item["sceneName"];
                var id = (string) item["id"];
                if (scene is { Length: > 0 and <= 128 } && id is { Length: <= 256 } && IsIndividualItem(id)) {
                    items.Add(ItemJson(scene, id, item["activated"]?.Type == JTokenType.Boolean && (bool) item["activated"]));
                }
            }
        }

        clean[SceneItemsProperty] = items;
        if (FoundItems(character) is { } found) {
            clean[FoundItemsProperty] = ModWorldData.CleanItems(found);
        }

        if (OwnsGhosts(character)) {
            clean[OwnGhostsProperty] = true;
        }

        if (character[MapProperty] is JObject map) {
            var cleanMap = new JObject();
            foreach (var name in MapLists) {
                cleanMap[name] = CleanMapList(map[name]);
            }

            clean[MapProperty] = cleanMap;
        }

        return clean;
    }

    /// <summary>
    /// Pone un personaje en el JSON de una partida completa (<c>playerData</c> y <c>sceneData</c>): sus campos y sus
    /// objetos de sala individuales en lugar de los de quien guardó la partida. Lo que falte se toma de
    /// <paramref name="defaults"/> (p. ej. personajes guardados con una versión anterior), salvo lo que antes era del
    /// mundo (<see cref="WasShared"/>): eso se queda como está en el mundo.
    /// </summary>
    /// <param name="sharedMap">
    /// Si el mapa es del mundo. Si no, el personaje lleva el suyo (uno nuevo, vacío; uno guardado antes de la 0.35.0, sin
    /// mapa propio, se queda con el del mundo).
    /// </param>
    public static void ApplyToWorld(JObject worldJson, JObject character, JObject defaults, bool sharedMap) {
        var playerJson = (JObject) worldJson["playerData"];
        ApplyFields(playerJson, defaults, character != defaults ? character : null);
        ApplyFields(playerJson, character);
        if (!sharedMap && character[MapProperty] is JObject map) {
            foreach (var name in MapLists) {
                playerJson[name] = CleanMapList(map[name]);
            }
        }

        if (worldJson["sceneData"]?["persistentBoolItems"] is not JArray sceneItems) {
            return;
        }

        var ownGhosts = OwnsGhosts(character);
        for (var i = sceneItems.Count - 1; i >= 0; i--) {
            var id = (string) sceneItems[i]["id"];
            if (IsIndividualItem(id) && (ownGhosts || !id.StartsWith(GhostPrefix, StringComparison.Ordinal))) {
                sceneItems.RemoveAt(i);
            }
        }

        if (character[SceneItemsProperty] is JArray items) {
            foreach (var item in items) {
                var entry = (JObject) item.DeepClone();
                entry["semiPersistent"] = false;
                sceneItems.Add(entry);
            }
        }
    }

    /// <param name="saved">Personaje guardado: lo que antes era del mundo y a él le falta no se toca.</param>
    private static void ApplyFields(JObject target, JObject source, JObject saved = null) {
        var serializer = Serializer;
        foreach (var property in source.Properties()) {
            if (!Fields.TryGetValue(property.Name, out var field) ||
                saved != null && saved[property.Name] == null && WasShared.Contains(property.Name)) {
                continue;
            }

            try {
                // Se comprueba que el valor se puede leer con el tipo del campo antes de copiarlo
                property.Value.ToObject(field.FieldType, serializer);
                target[property.Name] = property.Value.DeepClone();
            } catch (Exception e) when (e is JsonException or ArgumentException or FormatException or InvalidCastException) {
                Log.Warn($"Dato de personaje no válido en {property.Name}: se ignora");
            }
        }
    }

    /// <summary>
    /// Nombre con el que jugó el invitado la última vez: lo pone el host al guardarlo (no viene del otro PC, que
    /// <see cref="Sanitize"/> lo descarta), para reconocer a cada uno en las copias de seguridad.
    /// </summary>
    private const string NameProperty = "_name";

    private const int MaxNameLength = 32;

    public static void SetSavedName(JObject character, string name) {
        var clean = new string((name ?? string.Empty).Where(c => !char.IsControl(c)).Take(MaxNameLength).ToArray()).Trim();
        if (clean.Length > 0) {
            character[NameProperty] = clean;
        }
    }

    /// <summary>El nombre guardado (vacío si se guardó antes de la 0.53.0).</summary>
    public static string SavedName(JObject character) =>
        character?[NameProperty] is JValue { Type: JTokenType.String } value
            ? new string(((string) value).Where(c => !char.IsControl(c)).Take(MaxNameLength).ToArray())
            : string.Empty;

    /// <summary>Si el personaje ya guarda sus propios fantasmas de esencia (ver <see cref="OwnGhostsProperty"/>).</summary>
    private static bool OwnsGhosts(JObject character) =>
        character[OwnGhostsProperty] is JValue { Type: JTokenType.Boolean } marker && (bool) marker;

    private static JObject ItemJson(string scene, string id, bool activated) =>
        new() { ["sceneName"] = scene, ["id"] = id, ["activated"] = activated };
}

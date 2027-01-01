<div align="center">

# HKMultiplayer

**Mod cooperativo para Hollow Knight: juega el mundo entero con tus amigos, en red local o por internet.**

![Versión](https://img.shields.io/badge/versión-0.66.0-7fb2ff)
![Estado](https://img.shields.io/badge/estado-beta-f0c86a)
![Hollow Knight](https://img.shields.io/badge/Hollow%20Knight-1.5.12620-e8ecf3)
![Plataforma](https://img.shields.io/badge/plataforma-Windows%20%7C%20macOS%20%7C%20Linux%20%28experimental%29-2f5fb3)
![Idiomas](https://img.shields.io/badge/idiomas-11-7ddc8f)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-apoya%20el%20proyecto-ff5e5b?logo=ko-fi&logoColor=white)](https://ko-fi.com/yesidrobayo)
[![Discord](https://img.shields.io/badge/Discord-%C3%BAnete%20al%20servidor-5865F2?logo=discord&logoColor=white)](https://discord.gg/xAa9xr9P8h)

**Español** · [English](README.md) · [Cambios por versión](CHANGELOG.es.md)

<img src="docs/media/coop-hornet.gif" alt="Dos PCs en la misma partida peleando contra Hornet" width="966">

<sub>Dos PCs en la misma partida contra Hornet: los dos ven lo mismo a la vez. Pierden máscaras con sus golpes, se curan con
Focus (cada uno ve la curación del otro) y el HUD del compañero, arriba a la derecha, va al día. El PC 1 lleva la skin
Rick Knight (con su HUD). Hollow Knight es de Team Cherry.</sub>

</div>

> [!WARNING]
> **Versión beta.** Casi todo se ha probado jugando, también partidas largas por internet y por Steam con 3
> jugadores, pero algunas partes no se han probado del todo (ver
> [Estado de las pruebas](#estado-de-las-pruebas)). **Puede tener errores.** Haz una copia de tus partidas antes de
> jugar y, si algo falla, cuéntalo en el [servidor de Discord](https://discord.gg/xAa9xr9P8h) con tu `ModLog.txt` (*Multijugador › Reportar
> un problema* te guía).

Un jugador **hostea** un mundo coop y sus compañeros **se unen** por **Steam** (con una invitación o con *Unirse a la
partida*, sin abrir puertos) o con la dirección del host y el código de la partida:
comparten el mundo, se ven en tiempo real y pelean juntos contra los mismos enemigos y jefes. Hasta 8 jugadores
(más de 4 es experimental; el host puede bajar el tope en *Opciones › Jugadores en tus partidas*), escrito desde cero sobre la
Modding API de Hollow Knight.

## Índice

- [Funciones](#funciones)
- [Estado de las pruebas](#estado-de-las-pruebas)
- [Instalar](#instalar)
- [Cómo jugar](#cómo-jugar)
- [Color de la capa y skins](#color-de-la-capa-y-skins)
- [Problemas frecuentes](#problemas-frecuentes)
- [Ajustes de la partida](#ajustes-de-la-partida)
- [Tecnología](#tecnología)
- [Desarrollo](#desarrollo)
- [Créditos](#créditos)
- [Comunidad](#comunidad)
- [Apoyar el proyecto](#apoyar-el-proyecto)
- [Licencia y contribuciones](#licencia-y-contribuciones)

---

## Funciones

- **El juego entero y sus DLC, con hasta 4 jugadores**: la historia hasta todos sus finales, Hidden Dreams, The Grimm
  Troupe, Lifeblood y Godmaster, con sus Panteones jugados juntos hasta el Panteón de Hallownest.
- **Mundos coop**: hasta 4 mundos propios, guardados en el PC del host, aparte de tus partidas normales.
- **Cualquiera puede hostear el mundo**: mientras juegas como invitado, el mod guarda una copia del mundo en tu PC. Si no
  está el anfitrión de siempre, lo hosteas desde tu lista (*Copia de* y su nombre), y al volver a juntarse se suma lo que
  hizo cada uno. El anfitrión puede apagarlo.
- **Conexión**: por **Steam** (invitar y *Unirse a la partida*, sin abrir puertos) o por **IP** (red local o
  internet), las dos a la vez en la misma partida; con código de partida y todo cifrado, sin servidores propios. El
  invitado que pierde la conexión vuelve a entrar solo.
- **Jugadores**: los compañeros se ven en tiempo real con su nombre, animaciones, ataques, hechizos y amuletos, y
  también en el mapa.
- **Enemigos y jefes**: los mismos en todos los PCs (misma vida, mismos golpes, misma muerte); los jefes esperan a
  que estén todos.
- **Mundo compartido**: progreso, palancas, puertas, paredes rotas, ascensores, rejas, cofres y misiones de NPC, a la
  vez.
- **Revivir**: si caes con un compañero en pie, quedas tendido y te revive manteniendo Focus junto a tu cuerpo.
- **Sueños y cinemáticas**: se entra juntos a los sueños; los finales y los créditos se ven a la vez y se saltan por
  votación.
- **Personajes de cada jugador**: cada uno oye cada conversación desde el principio, y el personaje que se va tras
  hablar solo se va para quien habló con él.
- **Color de la capa**: cada uno elige el suyo para reconocerse en combate.
- **Skins**: compatibles con CustomKnight; los demás ven la tuya aunque no la tengan.
- **Panel en pausa**: ajustes del host, vida de los compañeros, dar geo, ir con un compañero, duelo amistoso,
  desatascarse, recargar la sala y volver al último banco.
- **Idiomas**: el mod sale en el idioma del juego, en sus 11: español, inglés, francés, alemán, italiano, portugués,
  ruso, chino simplificado y tradicional, japonés y coreano. Cambiar el idioma en las opciones cambia también los menús
  del mod.
- **Instalador**: una ventana para instalar, actualizar y desinstalar, que deja el juego como estaba.

<details>
<summary><b>Partida y conexión</b></summary>

- **Mundos coop** propios: hasta 4, guardados en el PC del host, en
  `C:\Users\<usuario>\AppData\LocalLow\Team Cherry\Hollow Knight\HKMultiplayer\Mundos` (una carpeta por mundo). Son
  aparte de las 4 ranuras del juego, que nunca se tocan. Desde el menú se crean, se hostean y se borran, y la página de
  hostear tiene un botón para abrir esa carpeta (copias de seguridad o pasarlos a otro PC). Cada vez que el host abre un
  mundo se hace una copia de seguridad en su carpeta `Copias` (las 10 últimas y una por día de los 10 días anteriores), y
  otra si un amigo llega con menos progreso del que tenía. El botón *Copias* de cada mundo muestra quién hay en cada
  copia y qué lleva cada uno, y restaura el mundo entero o solo el personaje de un amigo (lo de antes queda en otra
  copia, por si quieres deshacerlo).
- **Modos de mundo**: al crearlo se elige Clásico, Alma de Acero o Buscador de Dioses. En Alma de Acero, el que cae se
  levanta como siempre y el mundo solo se pierde si caen todos a la vez.
- **Desde una partida**: un mundo puede empezar como copia de una de tus 4 partidas (la original no se toca). Un
  invitado que entra de cero puede, sentado en un banco, **ponerse al nivel del host** (*Compañeros*): gana las
  habilidades, máscaras, vasijas, aguijón, muescas, amuletos, mapas y alfileres, llaves y objetos (farol, pase del
  tranvía...) y la esencia que el host tiene y él no, tras un resumen que hay que confirmar, y puede deshacerlo. Es
  opcional, y el host puede desactivarlo en su mundo.
- **Hostear y unirse** desde el menú principal (*Multijugador*): el host abre su mundo y comparte su **dirección**, el
  **puerto** (26950 por defecto) y el **código de la partida** (formato `ABCD-EFGH`). Botones para copiar el código y
  mostrar u ocultar la IP. Cada mundo conserva su código, y *Unirse a un mundo › Partidas recientes* te devuelve a las
  últimas en las que entraste con un botón, sin escribir nada.
- **Sala de espera**: al elegir un mundo se abre una sala antes de cargarlo. Todos ven quién está, su ping y quién está
  listo; el host puede cambiar ahí los ajustes de la partida y pulsa *Empezar* cuando estén todos. Con la partida ya
  empezada se puede seguir entrando con el mismo código.
- **Por Steam, sin abrir puertos**: al hostear se abre una sala de Steam. Tus amigos ven *Unirse a la partida* en su
  lista de amigos de Steam o tu partida en *Multijugador › Unirse a un mundo*, y desde *Pausa › Multijugador › Invitar
  amigos de Steam* invitas a quien quieras. Si el juego del amigo está cerrado, Steam lo abre y el mod entra solo. En
  *Multijugador › Opciones* eliges quién puede entrar por Steam: **amigos**, **solo invitados** o **nadie**.
- **Steam e IP a la vez**: en la misma partida unos pueden entrar por Steam y otros por IP. Quien no tenga Steam
  entra al host por IP, en la misma red o por internet.
- **Steam es opcional**: el mod no lo necesita. Usa solo las funciones normales de Steam (salas de amigos, invitaciones
  y su red), sin tocar sus archivos ni nada de tu cuenta, y el juego no tiene anticheat. Aun así, si prefieres no usar
  nada de Steam, juega por IP (red local o VPN) y en *Multijugador › Opciones* elige **nadie** en quién puede entrar por Steam.
- Funciona en **red local y por internet** (por Steam no hace falta abrir nada; por IP, en internet el host abre el
  puerto UDP en su router o se usa una VPN de red local como Radmin VPN, ZeroTier o Tailscale).
- **Personaje de cada invitado** guardado en el mundo del host: se envía en los bancos, cada 30 segundos y al salir.
  Al volver a unirte, recuperas tu personaje. Si el host cierra la partida, primero recoge los de los invitados.
- **Reconexión automática**: si un invitado pierde la conexión con el host (no si el host cierra la partida), vuelve
  al menú principal e intenta volver a entrar solo, hasta 12 veces, y carga otra vez el mundo con su personaje. *Esc*
  en el menú principal lo cancela.
- **Avisos** en pantalla: código de la partida, quién entra y sale, desconexiones y esperas de combate.
- **Panel en pausa** (*Pausa › Multijugador*): jugadores conectados con su ping, código, IP y cerrar o salir de la
  partida; *Compañeros*, *Tu caballero* (color de la capa, skin, volumen de revivir, mensajes rápidos y avisos de conexión) y *Ajustes de
  la partida*. Cada ajuste es un botón con su valor que cambia al pulsarlo.

</details>

<details>
<summary><b>DLC y Dios Hogar</b></summary>

- **Hidden Dreams**: el Defensor Blanco y el Príncipe Gris Zote, entrando juntos con el aguijón onírico.
- **The Grimm Troupe**: la misión de la Compañía, Grimm y el Rey de las Pesadillas, y el Grimmchild para todos.
- **Lifeblood**: la Colmena y su caballero, y la sangre vital como en el juego.
- **Godmaster**: cada jugador entra en Dios Hogar por su cuenta con el aguijón onírico junto a la Buscadora de Dioses.
  - **Panteones juntos**: cuando un jugador empieza un Panteón en su puerta, los que están en el Atrio entran con él,
    con las mismas ataduras, y el grupo pasa junto a cada jefe (también al salir de la sala de descanso). El que cae
    revive junto al grupo en la sala del siguiente jefe.
  - **Estatuas del Salón de los Dioses juntos**: cuando un jugador elige un nivel en una estatua, los que están en el
    salón entran con él en ese combate, y cada uno se apunta el nivel completado en su propia estatua.
  - **El final del Panteón de Hallownest es de cada jugador**: cada uno da los golpes finales con su propio botón de
    atacar y ve la cinemática del final al acabar el suyo, sin los caballeros ni los nombres de los compañeros.
  - La subida de la Radiancia: el abismo sube para todos cuando sube cualquiera, y cada uno reaparece en la última
    plataforma pasada.

</details>

<details>
<summary><b>Jugadores y efectos del compañero</b></summary>

- Se ve al compañero en tiempo real, con su **nombre encima**, sus animaciones y su orientación, con movimiento suave
  (interpolación que se adapta a la conexión).
- **Inventario propio** de cada uno: vida, alma, geo, máscaras y vasijas, aguijón y artes, amuletos y muescas, llaves,
  reliquias, mapas, esencia, compras, banco y sombra.
- Se ven y se oyen sus acciones con los efectos del juego:
  - **Tajos del aguijón** (de lado, arriba, abajo y en la pared), más grandes con Mark of Pride y Longnail y con el
    color de Fury of the Fallen.
  - **Artes del aguijón**: carga, Great Slash, Dash Slash y Cyclone Slash.
  - **Hechizos**: Vengeful Spirit y Shade Soul, Desolate Dive y Descending Dark, Howling Wraiths y Abyss Shriek.
  - **Movimiento**: dash y Shade Dash, doble salto, salto de pared, Crystal Heart, polvo al correr y saltar.
  - **Curación**, **aguijón onírico**, **golpes recibidos** y parpadeo de invulnerabilidad.
  - **Amuletos y acompañantes**: Grubberfly's Elegy, Flukenest, Defender's Crest (y su aura), Thorns of Agony,
    Dreamshield, Sharp Shadow, Glowing Womb, Weaversong y Grimmchild; el escudo de Carefree Melody y el caparazón de
    Baldur Shell (al salir, al parar un golpe y al romperse).
  - **Muertes**: en pinchos y en ácido, y la muerte de verdad (en Dios Hogar, o cuando caen todos); el destello de la
    recarga del Shade Dash.
  - **En las salas oscuras** la oscuridad se abre alrededor de cada compañero como alrededor de ti: se ve el túnel a su
    alrededor, no una pantalla negra.
  - El pasto y las telas se mueven a su paso.
- Los efectos son solo visuales: el daño real va por los golpes de cada uno.

</details>

<details>
<summary><b>Enemigos y jefes</b></summary>

- Cada enemigo lo mueve el PC del jugador **más cercano** y ataca a todos. Su vida, sus golpes y su muerte son los
  mismos en todos los PCs; los golpes de cualquiera le quitan vida en todos.
- **Proyectiles, crías e invocaciones** se crean en todos y dañan a todos (disparos, cristales, láseres, orbes del
  Maestro de Almas, bolas de Mawlek, agujas de Hornet, tarros del Coleccionista, barriles del Falso Caballero...).
- **Efectos y sonidos** de los enemigos, impactos, música de jefe, **nombre del jefe** al despertar y **barra de vida
  del jefe** con su nombre en el idioma del juego.
- **Piezas y trampas** de los jefes iguales en todos: el rayo del Guardián de Cristal y sus torretas, la aguja de
  Hornet, la cabeza del Falso Caballero...
- **Arenas por oleadas**: Señores Mantis, Coliseo de los Tontos (Bronce, Plata y Oro), Caballeros Vigía...
- **Los combates de jefe esperan a que estén todos los de la sala**, con un aviso de a quién se espera; mientras, el
  jefe es invulnerable. Los **diálogos antes de un combate** los ven todos y cada uno espera a que los demás terminen
  de leer.
- **Presentaciones de jefe** con todos los caballeros quietos, que recuperan el control a la vez.
- **Barras de vida de jefe** solo del jefe que está peleando; el Rey Vengamosca y la Madre Gruz cuentan como jefes.
- Si el jefe cambia de PC a mitad del combate (porque el otro está más cerca), sigue donde iba.
- Los enemigos muertos siguen muertos al volver a la sala, hasta descansar en un banco (como en el juego).

</details>

<details>
<summary><b>Mundo compartido</b></summary>

- **Progreso compartido en directo**: jefes vencidos, puertas, palancas, paredes rotas, salas visitadas y mapas.
- **Habilidades de cada jugador** (de movimiento, hechizos, aguijón onírico): cada uno consigue las suyas y ve la
  escena de recogerlas. Los personajes guardados con una versión anterior conservan las que ya tenían.
- **El botín cae en el mismo sitio** en todos los PCs: el geo de los enemigos, de las rocas y de los cofres.
- **Viajar juntos** (opción del host): cuando uno viaja en ciervo o a su Portal Onírico, los compañeros que están cerca
  de él van con él. En el ascensor grande entre Cruces y la Ciudad viajan todos los que van dentro.
- **Bancos compartidos**: todos los jugadores sentados uno al lado del otro en el mismo banco, nunca dentro de la
  pared.
- **Avisos de versión y actualizar desde el juego**: en el menú principal sale un aviso si hay una versión nueva o si
  el mod se acaba de actualizar (con sus novedades). Con una versión nueva, *Multijugador › Actualizar* baja siempre la
  última, solo los archivos que cambiaron (del mod y de la Modding API), desde las releases de GitHub; comprueba la firma
  y el hash de cada archivo antes de cambiar nada y se usa al volver a abrir el juego. Si la versión nueva es para otra
  versión de Hollow Knight (Steam actualizó el juego), ofrece el instalador en su lugar. Es una consulta a la lista pública de versiones de GitHub al abrir el juego; se desactiva en
  *Multijugador › Opciones › Buscar actualizaciones*.
- **Los invitados nuevos ven la cinemática del principio** (se puede saltar) antes de entrar al mundo del host.
- **Objetos de sala**: palancas, interruptores, puertas, paredes y suelos que se rompen, piedras de geo, rompibles,
  pasto, enredaderas, tarros de larva, estalactitas, letreros y decorados con su propia lógica.
- **Ascensores**: los mueve quien los usa y el otro lo ve moverse igual.
- **Rejas de batalla de un solo sentido**: si se cierran con uno dentro, el otro puede entrar a ayudar pero no salir.
- **Cofres**: si uno lo abre, el otro lo ve abierto; lo que sueltan es de cada uno.
- **Objetos individuales** (objetos brillantes, fragmentos de máscara y vasija, orbes de sueño): lo que recoge uno no
  desaparece para el otro.
- **Misiones de NPC**: Mr. Mushroom, Quirrel, Bretta, Zote, Tiso, Myla, Hornet, el Forjaguijones, la Compañía de
  Grimm... La misión no avanza dos veces.
- **Conversaciones de cada jugador**: lo que un personaje ya le contó a uno no se lo salta al siguiente (Zote ya no le
  pregunta al segundo por qué lo sigue molestando), y el personaje que se va o cambia de sitio tras hablar (Zote,
  Quirrel, Cloth, Tiso...) solo lo hace para quien habló con él.
- **Peligros animados al mismo ritmo** (sierras y pinchos del Palacio Blanco y del Camino del Dolor).
- Quien entra en una sala la encuentra como está: lo activado, lo roto, los enemigos muertos y los combates en marcha.

</details>

<details>
<summary><b>Funciones del coop</b></summary>

- **Revivir**: al morir con un compañero en pie no se muere, se cae. El cuerpo queda tendido con "† Nombre" y la
  cámara del caído sigue a su compañero. El compañero recibe un aviso y una flecha hacia el cuerpo; junto a él,
  **manteniendo Focus 2 s** y gastando 33 de alma, lo revive con 1 máscara. Si el compañero se sienta en un banco, los
  caídos reviven a su lado con toda la vida. Si caen todos, cada uno muere de forma normal y los invitados reaparecen en el banco del host (opción del host). Si mueres donde nadie
  podría ponerse a tu lado (en el aire sobre un pozo, en pinchos o en ácido), el cuerpo queda en el último suelo
  seguro, donde el juego te hace reaparecer tras un peligro. Mientras se revive suena la carga de Focus; su volumen lo
  elige cada uno en *Pausa › Multijugador › Tu caballero*.
- **Sombras compartidas**: cada uno ve la sombra del compañero y puede matarla; el dueño recupera su geo y su alma
  aunque esté en otra sala.
- **HUD del compañero** arriba a la derecha (nombre, máscaras, alma y dónde está), sus máscaras sobre su cabeza al
  cambiarle la vida y **flechas** en el borde de la pantalla hacia el compañero y los cuerpos.
- **Compañeros en el mapa**: con el mapa abierto, cada compañero sale como una brújula de su color, con su nombre,
  donde está, también dentro de las tiendas (si los dos llevan el Wayward Compass equipado), y en rojo en su cuerpo si
  está caído.
- **Barras de enemigos** opcionales sobre cada enemigo herido.
- **Cinemáticas compartidas**: los finales, los créditos y Mr. Mushroom se ven a la vez aunque estén en salas
  distintas; se saltan cuando todos votan ("Esperando a X para saltar 1/2"). La excepción es el final del Panteón de
  Hallownest: cada uno lo ve al acabar el suyo.
- **Sueños compartidos**: si uno entra en un sueño con el aguijón onírico, los compañeros de la misma sala entran con
  él. Al ganar salen todos; quien cae o muere sale solo. Jefes de sueño, Rey de las Pesadillas y Radiancia.
- **Grimmchild**: si uno lo recibe, el otro también.
- **Color de la capa** (*Pausa › Multijugador › Tu caballero › Color de la capa*): un color de la lista y un tono más
  oscuro o más claro; lo ven todos, también tú, y la máscara queda como en el juego. Con una skin puesta se ve la skin.
- **Skins** compatibles con CustomKnight (*Pausa › Multijugador › Tu caballero*): cuerpo, hechizos y efectos; se envían por la
  red del mod en segundo plano sin retrasar los golpes (la primera vez; luego quedan en una caché y cargan al
  momento), y se puede desactivar ver las de los demás.
- **Compañeros** (*Pausa › Multijugador › Compañeros*): la vida y el alma de cada uno y dónde está, su aguijón, sus
  muescas y los amuletos que lleva, **dar geo**, **ir con él** (apareces a su lado, también en otra sala),
  **desatascarse** (al último suelo seguro), **recargar la sala** y **volver al último banco** (el último donde
  descansaste, sin morir y sin perder geo; no en peleas, sueños, el Coliseo, el Palacio Blanco ni Godhome; viene apagado
  y lo activa el host en los ajustes de la partida). El host puede además **expulsar** a un jugador
  (pulsando dos veces): ya no puede volver a esa partida.
- **Duelo amistoso**: el botón **Duelo** de un compañero de tu sala lo reta, y él acepta con el mismo botón
  (*Aceptar duelo*). Cada golpe de aguijón o hechizo le quita una máscara al otro. Nadie cae ni muere: pierde quien se
  quedaría a cero, y al acabar cada uno recupera las máscaras que perdió. Termina con **Terminar duelo**, si se
  separan o si uno cae por otra cosa. No se puede en las peleas de la Ciudad de los dioses. Mientras dura, un letrero
  arriba en el centro lo recuerda.
- **Mensajes rápidos**: teclas **1** a **4** en el teclado. En el mando, pulsa **L3 o R3** (hundir un stick) y después
  inclina el **stick derecho** antes de 2 segundos, así nunca salen sin querer; volver a pulsar L3 o R3 cancela.
  1 o arriba, «¡Aquí!», marca tu sitio; 2 o derecha, «¡A por él!», marca el enemigo más cercano (la marca lo
  sigue); 3 o abajo, «¡Ayuda!»; 4 o izquierda, «¡Espera!». Una tecla o un botón que hayas asignado a una
  acción del juego no envía nada. Se apagan en *Pausa › Multijugador › Tu caballero › Mensajes rápidos* (los de tus compañeros se siguen viendo).
- **Chat**: pulsa **Enter** para escribir y Enter para enviar (Esc cancela), también sentado en un banco. Solo con
  teclado; con mando, los mensajes rápidos.
- **Chinchetas del mapa compartidas**: con «Mapa compartido», las chinchetas que cada uno pone en su mapa salen
  también en el de los compañeros.

</details>

---

## Estado de las pruebas

**Confirmado:**

- Conexión, mundos coop y personajes de los invitados.
- Enemigos de todas las zonas.
- Jefes: Mamá Gruz, Falso Caballero, Hornet, Mawlek, Maestro de Almas, Defensor del Estiércol, Nosk, Vasija Rota,
  Guardián de Cristal y Guardián Furioso, Señores Mantis, Uumuu, Coleccionista, Señor Traidor, Caballeros Vigía,
  Flukemarm, Rey Vengamosca, Grimm, Tirano de Almas, Hollow Knight, Recipiente Puro, Radiancia y Radiancia Absoluta.
- Coliseo de los Tontos: Bronce, Plata y Oro.
- Sueños: Campeón Fallido (el Falso Caballero del sueño), Hermano Perdido, Tirano de Almas, Defensor Blanco, Príncipe
  Gris Zote y Rey de las Pesadillas.
- Revivir (también el cuerpo en el último sitio seguro, sobre pinchos y ácido), sombras, HUD del compañero,
  compañeros en el mapa (también dentro de las tiendas), ajustes del host, cinemáticas, skins, ir con un compañero,
  misiones y conversaciones de NPC, plataformas de liana, el Menderbug, el mod en inglés y la reconexión automática
  (también cancelarla y rendirse).
- Instalar, actualizar y desinstalar.
- macOS (Apple Silicon, probado por la comunidad): instalar con el paquete de macOS, y hostear y unirse por IP.
- La historia entera con hasta 4 jugadores: todos los jefes, los sueños y los guerreros soñadores, los tres Soñadores,
  el Huevo Negro, el Hollow Knight (los dos finales) y la Radiancia, la Compañía de Grimm, Grey Prince Zote, el Coliseo
  de los Tontos, Zote y Cloth, el Panteón del Maestro de principio a fin y el Panteón de Hallownest hasta su final, que
  cada jugador acaba en su propio PC.
- 0.26.0: se revisó todo el mod. Los 172 fallos encontrados se arreglaron o se revisaron, y al comprobarlos salieron y
  se arreglaron 16 más.
- Partidas largas por internet entre PCs de verdad, también con 3 jugadores.
- Jugar por Steam entre cuentas distintas: crear la sala, invitar, unirse y la conexión por los relés de Steam.

**Aún sin confirmar:**

- Una partida con 4 jugadores entre PCs de verdad.
- Jugar entre un Mac y un PC con Windows, y en los Mac con Intel.
- Linux nativo (el paquete y su instalador están listos, pero nadie los ha probado aún).
- La versión experimental para Hollow Knight 1.5.78 entre PCs de verdad (ver
  [Con otros mods](#con-otros-mods-hollow-knight-1578-experimental)).

Limitaciones conocidas:

- El jefe ataca al jugador cuyo PC lo mueve, que es el más cercano, y por eso ataca a todos. Cambia de PC como mucho
  cada 8 s y, desde la 0.27.0, solo entre dos ataques (o tras 4 s sin pausa).
- El compañero y los enemigos que mueve otro PC se dibujan unas centésimas en el pasado, para que se muevan suave. En
  lo que cae muy rápido se nota un poco.

Más detalle en [docs/arquitectura.md](docs/arquitectura.md#limitaciones-conocidas).

---

## Instalar

> [!NOTE]
> Necesitas **Hollow Knight 1.5.12620 en Windows** (la versión actual de Steam; la de GOG también vale), **en macOS**
> (Steam, probado por la comunidad) **o en Linux** (con Proton, o nativo de forma experimental). Para jugar con otros
> mods hay una [versión experimental para la 1.5.78](#con-otros-mods-hollow-knight-1578-experimental). Todos los jugadores
> tienen que tener **la misma versión** de HKMultiplayer, y los de sistemas distintos pueden jugar juntos. La versión de
> Xbox/Game Pass no está probada.

> [!TIP]
> **¿Ya tienes la 0.54.0 o una más nueva? Actualiza desde el juego.** Cuando sale una versión nueva, abre
> *Multijugador* y pulsa **Actualizar a la …**: baja solo lo que cambió, comprueba que viene firmado por el mod y la
> instala para la próxima vez que abras el juego. El paquete de abajo solo hace falta para instalarlo la primera vez, o
> de nuevo si Steam actualiza Hollow Knight.

### Windows

1. Descarga `HKMultiplayer-<versión>.zip` de la página de [*Releases*](../../releases).
2. Cierra el juego, **descomprime el zip entero** y haz doble clic en **`HKMultiplayer Setup.exe`**.
3. En la ventana que se abre, comprueba la carpeta del juego y pulsa **Instalar**.
4. Abre Hollow Knight desde Steam: en el menú principal aparece **Multijugador**.

Windows puede avisar al abrir un archivo descargado de internet: pulsa *Ejecutar* (o *Más información › Ejecutar de
todas formas*). El instalador es de código abierto: su código está en [`tools/installer/launcher`](tools/installer/launcher).
Si prefieres no usarlo, instálalo a mano (más abajo).

<details>
<summary><b>Qué hace el instalador</b></summary>

- Busca la carpeta del juego (Steam, sus bibliotecas y las rutas típicas); si hay varias, la eliges en la lista, y si
  no la encuentra, con *Buscar…*.
- Comprueba que el juego es la versión 1.5.12620 (o la 1.5.78.11833, experimental) y que está cerrado, y que el paquete está completo (`SHA256SUMS.txt`).
- Guarda en `<juego>\HKMultiplayer-backup` una copia de cada archivo que cambia y lo apunta todo en `manifest.txt`.
- Quita el mod anterior **HollowKnightCoop** si está y aparta los demás mods a `Mods\Disabled`, diciéndote cuáles
  antes de instalar (los hechos para otra versión de la Modding API pueden romper el juego). En la 1.5.78 los deja en su
  sitio.
- Copia la Modding API y el mod, y comprueba lo copiado. Instalar una versión nueva encima es una actualización.
- Al abrirse mira en GitHub: si hay una versión más nueva que el paquete, un cartel arriba ofrece descargarla.
  **Novedades** (abajo a la derecha) enseña lo que trae esa versión, o la del paquete si no hay otra más nueva.
- **Desinstalar** deshace todo al revés: el juego queda como estaba. Tus mundos coop, partidas y skins no se tocan.
- **Mundos coop** hace copias de tus mundos y restaura los que elijas (con Hollow Knight cerrado); los demás no se
  tocan, y antes de restaurar se copia lo que había. Al instalar o actualizar se hace una copia sola si algún mundo
  cambió. Se guardan en `HKMultiplayer\Copias de mundos`, junto a la carpeta de los mundos: las que haces tú no se
  borran nunca; de las automáticas y las de antes de restaurar quedan las 5 últimas.
- No lo mezcles con Lumafly ni Scarab en la misma carpeta: su interruptor de "vanilla" mueve los mismos archivos, y
  entonces desinstalar puede no dejar el juego exactamente como estaba (lo arregla *Verificar integridad* de Steam).
- También funciona en la consola: `start /wait "" "HKMultiplayer Setup.exe" /install "D:\Juegos\Hollow Knight"` (o
  `/uninstall`). Para los mundos: `/backup-worlds`, `/list-worlds` y `/restore-worlds <copia> [mundo|all]`.

</details>

¿Prefieres no usar el instalador? El `LEEME.txt` (español) y el `README.txt` (inglés) del paquete explican la
**instalación a mano**, cómo abrir el puerto y qué hacer si algo falla.

### Con otros mods: Hollow Knight 1.5.78 (experimental)

La mayoría de los mods, como Randomizer, están hechos para una versión anterior del juego, la **1.5.78.11833**. El mismo
paquete de Windows trae también una versión experimental de HKMultiplayer para ella, para jugar en cooperativo con ellos.

1. En Steam, abre *Propiedades › Betas* de Hollow Knight y elige **1.5.78.11833**. Antes, apaga *Steam Cloud* o haz una
   copia de tus partidas.
2. Instala tus mods como siempre, por ejemplo con Lumafly o Scarab.
3. Abre **`HKMultiplayer Setup.exe`** y pulsa **Instalar**. Detecta la versión del juego y deja tus otros mods en su
   sitio.

- **Todos necesitan la versión 1.5.78.11833 del juego.** No se puede jugar con alguien que tenga la 1.5.12620, y los
  mundos coop de una versión no se abren en la otra.
- **Randomizer 4 funciona en cooperativo:** lo que encuentra uno lo reciben todos, también con las puertas sorteadas.
  Todos necesitan la misma versión de Randomizer y de ItemChanger.
- **También se actualiza desde el juego,** desde la 0.65.0: solo cambia HKMultiplayer, nunca la Modding API ni tus otros mods.
  Para pasar de la 0.64.0 a la 0.65.0, usa el instalador.
- **Los demás mods funcionan, pero no se sincronizan:** lo que añaden puede no verse igual para todos.
- **Aún sin probar:** jugar por Steam entre dos cuentas, la vibración del mando, macOS y los mods que amplían
  Randomizer.

Si no usas otros mods, quédate en la versión actual del juego: es la más probada.

### macOS (probado por la comunidad)

El soporte de macOS lo aportó y lo probó [Liam Murray](https://github.com/Lermatroid) en Apple Silicon.

1. Descarga `HKMultiplayer-<versión>-macOS.zip` de la página de [*Releases*](../../releases).
2. Cierra el juego, haz doble clic en el zip para descomprimirlo y luego en **`Install HKMultiplayer.command`**.
3. Abre Hollow Knight desde Steam: en el menú principal aparece **Multijugador**.

La primera vez macOS bloquea el instalador porque no está firmado: pulsa *OK* y luego *Ajustes del Sistema ›
Privacidad y seguridad › Abrir igualmente*. El instalador es un script corto, en
[`tools/installer/macos`](tools/installer/macos), que copia la Modding API y el mod en el juego. Para desinstalar, usa
*Verificar integridad de los archivos del juego* de Steam. El `LEEME.txt` y el `README.txt` del paquete tienen los
detalles.

El paquete de macOS solo se puede armar en un Mac (su Modding API se compila contra el juego de macOS). Si una versión
aún no lo tiene, puedes armarlo tú: mira [Desarrollo](#desarrollo).

### Linux

- **Con Proton** (Steam Play con la versión de Windows): usa el paquete de Windows. Se instala de dos formas:
  1. **Con el instalador, a través de Wine.** Necesita **Wine Mono**: sin él, el instalador no arranca (la terminal dice
     `Wine Mono is not installed`). Descarga de [WineHQ](https://dl.winehq.org/wine/wine-mono/) el
     `wine-mono-<versión>-x86.msi` que corresponde a tu versión de Wine e instálalo con
     `wine msiexec /i wine-mono-<versión>-x86.msi`. Después ejecuta `wine "HKMultiplayer Setup.exe"` y elige la carpeta del
     juego que usa Proton (en Wine, las carpetas de Linux están en la unidad `Z:`). Probado con Wine 9.0 y Wine Mono 8.1.0.
  2. **A mano,** copiando los archivos en la carpeta del juego como explica el `LEEME.txt` del paquete.
- **Nativo (experimental, aún sin probar)**: la versión de Linux del juego con `HKMultiplayer-<versión>-Linux.zip` y su
  `install.sh`. Igual que el de macOS, se arma en Linux (`bash tools/package-linux.sh`). Si lo pruebas, cuéntanos en el
  [servidor de Discord](https://discord.gg/xAa9xr9P8h) si funciona.

---

## Cómo jugar

1. **Host**: menú principal › *Multijugador* › *Hostear un mundo* › *Nuevo mundo* (o elige uno) › *Crear y hostear*.
   Con Steam, tus amigos ya pueden unirse; para invitar a alguien: *Pausa › Multijugador › Invitar amigos de Steam*.
   Por IP, pasa tu **IP**, el **puerto** (26950) y el **código** que sale en pantalla (también en
   *Pausa › Multijugador*).
2. **Invitado por Steam**: acepta la invitación o pulsa *Unirse a la partida* en la lista de amigos de Steam (también
   *Multijugador › Unirse a un mundo › Unirse a…*). Si estás jugando tu partida normal, sal al menú principal y entras
   solo.
3. **Invitado por IP**: menú principal › *Multijugador* › *Unirse a un mundo*, con la dirección, el puerto y el código.
   Las siguientes veces, el botón *Volver con…* de *Partidas recientes*.
4. **Por internet por IP**: el host abre el puerto **UDP 26950** en su router (o se usa Radmin VPN, ZeroTier o
   Tailscale). Por Steam o en la misma casa no hace falta abrir nada.

## Color de la capa y skins

Para que en combate cada uno sepa cuál es su caballero.

### Color de la capa

1. Durante una partida: *Pausa › Multijugador › Tu caballero*.
2. Pulsa **Color de la capa** para pasar al siguiente color de la lista. Cada nombre sale escrito en su color;
   *Original* es la capa del juego.
3. Pulsa **Tono** para el mismo color más oscuro o más claro (de *Muy oscuro* a *Muy claro*).
4. Se ve al momento, en tu caballero y en las pantallas de los demás, y se guarda para las próximas partidas. Solo
   cambia la capa: la máscara queda como en el juego.

Lo más cómodo es que cada uno elija un color distinto. Si llevas una skin, los demás ven la skin y no el color.

### Skins

1. Consigue una skin de **CustomKnight**: es una carpeta con `Knight.png` y, si quiere, `Sprint.png`, `Unn.png`, los
   hechizos (`VS.png`, `Wraiths.png`, `VoidSpells.png`), `Fluke.png`, `Hatchling.png`, `Hud.png`, `Geo.png`,
   `OrbFull.png` y `DreamArrival.png`. Lo que falte se ve como en el juego.
2. Copia la carpeta entera dentro de `Mods/HKMultiplayer/Skins/`. El botón *Abrir la carpeta de skins* la abre. Si
   tienes CustomKnight instalado, sus skins también salen en la lista.
3. Pulsa *Tu skin* en *Pausa › Multijugador › Tu caballero* hasta que salga la tuya.
4. Los demás la ven aunque no la tengan: se les envía por la red del mod en segundo plano la primera vez (hasta 32 MB,
   imágenes PNG de hasta 4096×4096) y después queda guardada en su PC. El HUD, el geo, el orbe
   de alma y la llegada a los jefes del Hogar de los Dioses los ves solo tú.
5. Si no quieres ver las skins de los demás, pon *Skins de los demás* en *No*: los verás con el caballero normal
   y con el color de capa que eligió cada uno.

---

## Problemas frecuentes

| Qué pasa | Qué hacer |
|---|---|
| No sale **Multijugador** en el menú | Vuelve a instalar. Comprueba que el juego es la versión 1.5.12620. Si sigue sin salir, avísalo en Discord con tu `ModLog.txt`. |
| El invitado no puede unirse | Los dos con **la misma versión** del mod. Por IP: dirección, puerto y código bien escritos y, por internet, el puerto UDP 26950 abierto en el router del host (o Steam, que no necesita nada). |
| Se corta la conexión | Las VPN y el Wi-Fi débil cortan a menudo; prueben por cable o por Steam. El `ModLog.txt` de los dos dice cuándo dejó de llegar la conexión y por qué se cortó. |
| Lag o tirones | Cierra lo que gaste mucha CPU o tarjeta gráfica (otros juegos, grabación, navegador con vídeo). Si el `ModLog.txt` dice «El juego estuvo parado», fue el PC; si dice «El mod tardó … ms», es del mod: avísalo en Discord. |
| Algo distinto en cada PC (un enemigo, una puerta, un objeto) | El mod lo comprueba solo cada pocos segundos y lo corrige con lo del host («Tu partida no coincidía con la del host: corregida»). Si se repite, manda el `ModLog.txt` de los dos. |
| Otro mod deja de funcionar | El instalador aparta los demás mods a `Mods\Disabled`. Si vuelves a activar uno, necesita sus propias dependencias (CustomKnight necesita Satchel) y la versión de la Modding API de este paquete. |
| El antivirus borra el instalador | Es un falso positivo: el instalador es de código abierto ([`tools/installer/launcher`](tools/installer/launcher)) y cada release trae su SHA256 para comprobar el zip. |
| Steam actualizó el juego | La actualización sustituye la Modding API y el juego vuelve a ir sin mods. Espera a la versión del mod para la nueva; para dejarlo limpio, *Desinstalar* en el instalador. |

Los problemas se avisan en el **[servidor de Discord](https://discord.gg/xAa9xr9P8h)**, en `#bug-reports` (el servidor está en inglés). Lo más
fácil: **Multijugador › Reportar un problema** (en el menú principal o en la pausa). Su botón **Reportar en Discord**
abre el servidor y una carpeta con una copia limpia de tu registro, sin tu carpeta de usuario, tu nombre de usuario ni
el del PC, direcciones IP ni códigos de partida, lista para adjuntarla al formulario. No se envía nada hasta que lo
publiques tú.

Para avisar de un problema usa primero *Multijugador › Reportar un problema*: prepara una copia limpia de tu registro,
lista para adjuntar. Solo si el juego no abre, tu `ModLog.txt` original está en
`C:\Users\<tu usuario>\AppData\LocalLow\Team Cherry\Hollow Knight\ModLog.txt` (en macOS,
`~/Library/Application Support/unity.Team Cherry.Hollow Knight/`; en Linux, `~/.config/unity3d/Team Cherry/Hollow
Knight/`). Lleva los nombres de jugador de la partida, pero no el de tu PC ni el de Windows, ni rutas de tu usuario.

---

## Ajustes de la partida

Los decide el host en *Pausa › Multijugador › Ajustes de la partida*, se guardan en cada mundo y los invitados los ven
al momento sin poder cambiarlos. Van por grupos: vida y dificultad, caer y revivir, pantalla, mapa, viajes y partida.

| Ajuste | Valores | Por defecto |
|---|---|---|
| Vida de los jefes | 1× · 1,25× · 1,5× · 1,75× · 2× · 2,5× · 3× · 4× | 1,5× |
| Vida de los enemigos | 1× · 1,25× · 1,5× · 2× | 1× |
| Más vida solo con compañero en la sala (si la de abajo está en No) | Sí · No | Sí |
| Vida extra igual para toda la partida | Sí · No | Sí |
| Daño recibido | 0,5× · 1× · 1,5× · 2× | 1× |
| Revivir | Sí · No | Sí |
| Tiempo para revivir | 1 · 2 · 3 · 5 s | 2 s |
| Alma para revivir | 0 · 33 · 66 · 99 | 33 |
| Máscaras al revivir | 1 · 2 · 3 · Todas | 1 |
| Invulnerable al revivir | 1 · 2 · 3 · 5 s | 2 s |
| Revivir en el banco del compañero | Sí · No | Sí |
| Curar al compañero con Focus (mantener Focus pegado a un compañero herido le cura a él con tu alma) | Sí · No | No |
| Nombres · Vida del compañero · Flechas · Compañeros en el mapa · Avisos · Barra del jefe | Sí · No | Sí |
| Barras de enemigos | Sí · No | No |
| Regalar geo · Permitir ir con un compañero | Sí · No | Sí |
| Saltar cinemáticas | Votación · Cualquiera | Votación |
| Viajar juntos (ciervo y Portal Onírico) | Sí · No | Sí |
| Copia del mundo para los invitados (para que puedan hostearlo si no está el host) | Sí · No | Sí |
| Volver al último banco (un botón en la pausa te lleva allí sin morir; no en peleas ni en sueños) | Sí · No | No |
| Mapa compartido (con No, cada jugador tiene su propio mapa) | Sí · No | Sí |
| Reaparecer con el host (cuando caen todos) | Sí · No | Sí |
| Ponerse al nivel del host (invitados, desde un banco) | Sí · No | Sí |
| Compañeros en el mapa sin brújula | Sí · No | No |
| La pausa para el juego (con No, abrir la pausa no te protege en combate) | Sí · No | No |
| Compartir objetos (lo que recoge uno lo reciben todos: habilidades, amuletos, llaves, fragmentos de máscara y de vasija… no el geo ni la esencia). Cuenta desde que se activa; para lo que el host ya tenía, «Ponerse al nivel del host» | Sí · No | No |
| PvP (los jugadores pueden herirse entre ellos en cualquier momento, sin duelo) | Sí · No | No |

La vida de los jefes y de los enemigos es la vida extra con un compañero: cada compañero más suma lo mismo otra vez
(1,5× es 2× con tres jugadores y 2,5× con cuatro; desde el quinto jugador, cada uno suma la mitad). Con «Vida extra
igual para toda la partida» (por defecto) cuentan todos los jugadores, estén donde estén: la vida y el daño de cada golpe son siempre los mismos. Si la apagas, cuentan solo los
compañeros de tu sala. En los dos casos un compañero caído sigue contando: si tumban a uno, el jefe no se vuelve más
fácil para los que quedan, porque la idea es levantarlo y seguir pegando juntos. Los jefes que se aturden tras unos golpes (Hornet,
Vasija Rota, Grimm...) necesitan tantas veces más golpes como jugadores haya en la sala, así no se pasan el combate
aturdidos cuando pegan varios a la vez.

---

## Tecnología

| Componente | Para qué se usa |
|---|---|
| **Hollow Knight Modding API** (Unity 6) | Carga del mod y ganchos del juego. Versión modificada para 1.5.12620, incluida en [`modding-api/`](modding-api). La versión experimental para la 1.5.78 usa la API 77 oficial; su código está en la rama [`hk-1.5.78`](https://github.com/Yesid-Robayo/HKMultiplayerMOD/tree/hk-1.5.78). |
| **MonoMod** | Ganchos sobre el código del juego (`MMHOOK_*.dll`, `MonoMod.RuntimeDetour`). |
| **PlayMaker** | Lectura y control de las máquinas de estados del juego: enemigos, jefes, ascensores, rejas, arenas, diálogos. |
| **BouncyCastle** | Cifrado: X25519, HKDF-SHA256 con el código de la partida y ChaCha20-Poly1305 en cada paquete. |
| **Steamworks.NET** (el que trae el juego) | Salas de Steam, invitaciones y conexión entre cuentas (SteamNetworkingMessages, directa o por los relés de Valve) para jugar sin abrir puertos. |
| **Unity UI** | Menús con el estilo del juego, avisos y HUD del compañero (con los sprites del HUD del juego). |

- **Red propia sobre UDP o Steam**: canales fiable y no fiable, transferencias grandes troceadas (el mundo al unirse), latido y
  desconexión limpia, sin memoria nueva por paquete para no provocar tirones.
- **Seguridad**: solo entra quien conoce el código de la partida; todo viaja cifrado y autenticado, también por Steam
  (Steam solo lleva los paquetes). Por Steam solo se aceptan conexiones de amigos, de los de la sala o del host al que
  te unes.
- **Sin servidores propios**: por IP la conexión es directa entre los PCs; por Steam la lleva Steam.

---

## Desarrollo

> [!NOTE]
> Los identificadores del código están en inglés; los comentarios, los registros y el documento de arquitectura de
> `docs/`, en español.

<details>
<summary><b>Estructura del repositorio</b></summary>

| Carpeta | Contenido |
|---|---|
| `src/HKMultiplayer/Net/` | Transporte UDP, canales, cifrado y código de partida (sin Unity, se prueba fuera del juego). |
| `src/HKMultiplayer/Session/` | Sesión: host y unirse, jugadores, salas y dueño de cada sala, reparto de mensajes. |
| `src/HKMultiplayer/Game/Players/` | Estado de los jugadores, interpolación, avatares del compañero y sus efectos. |
| `src/HKMultiplayer/Game/World/` | Mundos coop, guardado, personajes de los invitados, progreso compartido y misiones de NPC. |
| `src/HKMultiplayer/Game/Features/` | Funciones del coop: estado de cada jugador, ajustes del host, revivir, sombras, HUD, compañeros en el mapa, barras, regalar geo, ir con un compañero, sueños, cinemáticas, skins. |
| `src/HKMultiplayer/Game/Scene/` | Objetos de sala, rompibles, ascensores y rejas, controladores de batalla, enemigos y jefes, peligros animados. |
| `src/HKMultiplayer/UI/` | Menús, avisos, idioma y el lienzo del HUD del coop. |
| `src/HKMultiplayer/Testing/` | Herramientas de desarrollo; no se activan en una partida normal. |
| `modding-api/` | Código de la Modding API (hk-modding/api, MIT) para Unity 6: rama `hk-beta-branch-unity-6-update` de `SFGrenade/api` (PR hk-modding/api#164, commit `468f579`) con cambios propios. Sin los archivos del juego. |
| `tests/` | Pruebas del transporte fuera del juego (`tests/NetTests`). |
| `tools/` | Preparar el PC (`setup-dev.sh`), compilar e instalar (`test-cycle.sh`), paquetes (`package.sh`, `package-mac.sh`, `package-linux.sh`) e instaladores. |
| `docs/` | [Arquitectura](docs/arquitectura.md): cómo funciona el mod por dentro. |
| `lib/`, `vendor/` | *(solo local, no se suben)* DLL del juego y de la Modding API. |

Las DLL del juego son de Team Cherry y no están en el repositorio: se sacan del juego instalado.

</details>

### Compilar (también en otro PC)

Necesitas Hollow Knight 1.5.12620 instalado, el SDK de .NET (`dotnet`) y Git Bash.

```bash
git clone https://github.com/Yesid-Robayo/HKMultiplayerMOD.git
cd HKMultiplayerMOD
bash tools/setup-dev.sh "C:/Program Files (x86)/Steam/steamapps/common/Hollow Knight"   # una vez
bash tools/test-cycle.sh --game     # compila el mod y lo instala en el juego
dotnet run --project tests/NetTests # pruebas del transporte
bash tools/package.sh               # paquete para jugadores: out/package/HKMultiplayer-<versión>.zip
```

`setup-dev.sh` copia la carpeta `Managed` del juego **sin modificar** a `modding-api/Vanilla`, compila la Modding API
y deja `lib/` y `vendor/`. Si el juego ya tiene la Modding API, usa los originales que guardó el instalador
(`HKMultiplayer-backup`); si no los hay, pide verificar la integridad de los archivos del juego en Steam. Para cambiar la
Modding API se edita `modding-api/` y se vuelve a ejecutar.

En macOS hacen falta el SDK de .NET y Mono (`brew install mono`, que ejecuta los parcheadores de la Modding API) en vez
de Git Bash. `setup-dev.sh` y `test-cycle.sh` usan por defecto la carpeta de Steam en `~/Library/Application Support`,
las pruebas del transporte corren en Mono (ahí se saltan las de memoria) y `bash tools/package-mac.sh` arma
`out/package/HKMultiplayer-<versión>-macOS.zip`. El paquete de macOS se arma en un Mac: su Modding API se compila contra
el juego de macOS.

En Linux (experimental, aún sin probar) va igual: el SDK de .NET y Mono, `setup-dev.sh` y `test-cycle.sh` usan por
defecto la carpeta de Steam en `~/.local/share/Steam`, y `bash tools/package-linux.sh` arma
`out/package/HKMultiplayer-<versión>-Linux.zip` con su `install.sh`. Se arma en Linux, contra el juego de Linux.

---

## Créditos

- **[Hollow Knight](https://www.hollowknight.com/)** es de **Team Cherry**. Este mod es un proyecto no oficial de
  aficionados y no está afiliado a Team Cherry. El repositorio no contiene archivos del juego; el paquete de jugadores,
  como las versiones oficiales de la Modding API, incluye `Assembly-CSharp.dll` y `TeamCherry.Localization.dll` del
  juego ya modificados por la Modding API.
- **[Hollow Knight Modding API](https://github.com/hk-modding/api)** (MIT), con la adaptación a Unity 6 de
  [SFGrenade](https://github.com/SFGrenade/api).
- **[MonoMod](https://github.com/MonoMod/MonoMod)**, **[Mono.Cecil](https://github.com/jbevain/cecil)**,
  **[unity-scene-repacker](https://github.com/jakobhellermann/unity-scene-repacker)**,
  **[BouncyCastle](https://www.bouncycastle.org/)** y **[Newtonsoft.Json](https://www.newtonsoft.com/json)**, todos MIT
  (avisos completos en [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt)).
- Skins compatibles con **CustomKnight**.
- **Soporte de macOS** de [Liam Murray](https://github.com/Lermatroid) (instalador, paquete de macOS y herramientas para
  compilar).
- **Uso de IA:** este mod se desarrolló con ayuda de herramientas de inteligencia artificial.

---

## Comunidad

Únete al **[servidor de Discord](https://discord.gg/xAa9xr9P8h)** para pedir ayuda, reportar fallos con un formulario,
encontrar con quién jugar y recibir un aviso cuando salga una versión nueva. El servidor está en inglés.

## Apoyar el proyecto

HKMultiplayer es gratis y lo hace una sola persona. Si te gusta y quieres apoyarlo, puedes invitarme a un café en
**[Ko-fi](https://ko-fi.com/yesidrobayo)**. No es obligatorio: avisar de errores con tu `ModLog.txt` también ayuda mucho.

## Licencia y contribuciones

- El código de HKMultiplayer tiene licencia **[MIT](LICENSE)**. Se entrega **tal cual, sin ninguna garantía**: úsalo
  bajo tu propia responsabilidad y haz copia de tus partidas. La Modding API de [`modding-api/`](modding-api) mantiene
  su propia licencia MIT.
- **No se aceptan *pull requests*** (se cierran automáticamente). Los errores y las ideas, en el [servidor de Discord](https://discord.gg/xAa9xr9P8h); ver
  [CONTRIBUTING.md](CONTRIBUTING.md).
- Los problemas de seguridad se avisan en privado: [SECURITY.md](SECURITY.md).

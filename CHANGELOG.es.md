# Cambios por versión

**Español** · [English](CHANGELOG.md)

Qué trajo y qué arregló cada versión de HKMultiplayer, de la más nueva a la más vieja. Las versiones publicadas
tienen su zip, sus notas completas en inglés y en español y su SHA256 en
[Releases](https://github.com/Yesid-Robayo/HKMultiplayerMOD/releases). **Todos los jugadores necesitan la misma
versión**: dos versiones distintas no pueden jugar juntas.

Al publicar una versión nueva, se añade aquí arriba con lo mismo que su sección *Novedades* de las notas de la release.

## 0.66.0 (sin publicar todavía)

- **Arreglado: en la tercera prueba del Coliseo, a veces no salía ningún enemigo tras los dos Retorcedores de Almas** y no se
  podía seguir. Podía pasar si un jugador caía en una oleada anterior. Reportado en Discord.

## 0.65.0

- **Nuevo: la versión para Hollow Knight 1.5.78 se puede actualizar desde el juego.** El botón **Actualizar** cambia solo HKMultiplayer y
  deja como están la Modding API y tus otros mods. En la 1.5.78, pasar de la 0.64.0 a la 0.65.0 todavía necesita el
  instalador; desde ahí basta con el botón.
- **Arreglado: tras vencer al Hollow Knight no se veía tu vida y Focus dejaba al caballero atascado.** Pasaba al volver al banco después
  de los créditos. Reportado en Discord.
- **Arreglado: a veces el Hollow Knight no caía al romper sus cadenas.** Pasaba cuando dos jugadores rompían cadenas distintas casi a la
  vez. Reportado en Discord.
- **Arreglado: con una skin, la estela de tu propio dash sombrío salía con el dibujo del juego,** aunque tus compañeros sí la veían con la
  skin. Reportado en Discord.
- **Arreglado: al entrar en la pelea de Hornet Centinela detrás de tu compañero podías caer bajo el suelo** y quedarte ahí atrapado.
  Pasaba si la pelea empezaba mientras seguías en el pozo de entrada. Reportado en Discord.

## 0.64.0

- **Nuevo: juega con otros mods, como Randomizer (experimental).** El paquete de Windows trae también una versión para Hollow Knight
  1.5.78.11833, para la que están hechos la mayoría de los mods. Con Randomizer 4, lo que encuentra uno lo reciben todos. Aún no se ha
  probado entre PCs de verdad y puede tener fallos; el README explica cómo instalarla. Si no usas otros mods, para ti no cambia nada.
- **Arreglado: las skins tardaban muchísimo en llegar al compañero al jugar por Steam.** Steam las mandaba mucho más despacio de lo que
  podía. El mundo del anfitrión también llega antes al unirse. Si tu internet va lento, la partida sigue yendo primero y las skins
  esperan.
- **Copias de tus mundos coop desde el instalador.** El botón **Mundos coop** hace una copia de tus mundos y restaura los
  que marques sin tocar los demás. Antes de restaurar guarda lo que había, y al instalar o actualizar se hace una copia
  sola si algo cambió.
- **El aviso de conexión ya no estorba en el centro.** Con un ping alto, el texto amarillo se quedaba arriba en el centro todo el rato.
  Ahora sale abajo a la izquierda y más pequeño.
- **Nuevo: se pueden ocultar los avisos de conexión.** En *Pausa › Multijugador › Tu caballero › Avisos de conexión* cada jugador elige:
  *Todos*, *Solo cortes* (sin el del ping alto) o *Ninguno*.
- **Nuevo: elige a quién mirar mientras estás caído.** Izquierda y derecha cambian entre los compañeros que siguen en pie, también
  los de otras salas. Tu cuerpo se queda donde caíste y te pueden revivir como siempre.
- **El texto para revivir a alguien se cortaba** si había caído junto al borde de la pantalla. Ahora sale siempre entero.
- **Tres o más jugadores comprando lo mismo a la vez con «Compartir objetos».** Uno podía quedarse sin la devolución. Ahora recuperan
  el geo todos menos el que paga.
- **Arreglado: las estaciones de ciervo podían cobrar a dos jugadores.** Si tu compañero pagaba mientras tenías la pregunta abierta, al
  decir que sí también se te cobraba. Ahora la pregunta se cierra y conservas tu geo.
- **Arreglado: dos jugadores usando el mismo peaje a la vez** podían quedarse los dos sin moverse y sin ver la pregunta. Ahora le sale a
  uno y el otro sigue moviéndose. También puedes usarlo justo después de que tu compañero diga que no.
- **Menos trabajo para los invitados en las peleas de jefes.** Repetir algunos ataques, como el teletransporte del Tirano de Almas,
  recorría la sala entera cada vez.
- **Tus amigos ya no ven «Coop (0) · None» en Steam** mientras te unes o reconectas.

## 0.63.0

- **Grimm y el Rey Pesadilla se ven igual en las dos pantallas.** Al cambiar de objetivo, quien no lo movía dejaba de ver
  sus murciélagos, columnas de fuego, humo y pinchos, que aun así dañaban, y el jefe cambiaba de objetivo a mitad de un
  ataque. Ahora se ven y se oyen en todas, los pinchos salen en el mismo sitio y solo cambia entre ataques. Reportado en
  Discord.
- **Ataques de jefes que faltaban en una de las pantallas.** Quien no movía al jefe no veía la descarga que Uumuu lanza sobre
  un jugador, la estela de fuego de las embestidas del Rey Pesadilla (que quemaba igual), el destello de los murciélagos de
  Grimm ni el polvo de las embestidas y saltos de Sly, Oro y Mato. Ahora se ven en todas.
- **La pintura de Sheo.** Sus gotas desaparecían sin salpicar ni sonar en una de las pantallas, y la sala se quedaba sin
  pintar. Ahora salpican y dejan las mismas manchas del mismo color para todos, también para quien entra después.
- **El humo del Señor Desleal.** Quien cargaba la sala un poco más tarde lo veía todo el combate con el polvo de su entrada y
  sin su niebla.
- **Sonidos de jefes que no paraban.** Pasos y arrastres en bucle, como el de Grimm al esquivar, seguían sonando el resto del
  combate en una de las pantallas.
- **La barra de vida de Mato decía «Oro».** En el combate de los dos hermanos, cada barra lleva ahora su nombre.
- **Bombas de Uumuu.** Al reventar una medusa, su misil y su explosión salían en sitios distintos en cada pantalla, o se
  quedaba quieta en el aire. Ahora salen en el mismo punto para todos. Reportado en Discord.
- **Sly ya no se mete bajo el suelo.** En su última fase, quien no lo movía podía verlo pasar por debajo del suelo o detrás
  de una pared al pararse. Lo mismo podía pasar con cualquier enemigo muy rápido. Reportado en Discord.
- **Sly, Oro y Mato seguían atacando a quien ya había caído.** Después de levantarse para su siguiente fase, si caía el
  jugador al que atacaban, seguían yendo contra él. Ahora van a por quien sigue en pie.
- **La llegada a los jefes de los Panteones.** Quien no abría la puerta podía moverse, invisible, mientras su caballero aún
  salía del sueño, y el jefe ya podía pegarle. Ahora nadie se mueve ni recibe daño hasta que aparece. Reportado en Discord.
- **La skin también se ve en esa llegada**, si trae la hoja `DreamArrival.png` de CustomKnight.
- **El halo de la Radiancia Absoluta.** En una de las pantallas no salía, y se veía una bola blanca pegada a ella todo el
  combate.
- **Una pelea podía no empezar.** Si uno volvía a cargar la sala justo después de entrar (por ejemplo, al reaparecer) o con la
  pelea ya en marcha, algunos jefes se quedaban sin despertar. Se vio con Nosk alado.
- **«Compartir objetos» daba dos veces la llave del Acechador Pálido.** El objeto seguía en el suelo del compañero y, al cogerlo
  también, los dos recibían otra. Ahora desaparece al recogerlo uno. Lo mismo con las muescas de amuleto que salen así.
- **Entrar con la pelea empezada.** Las criaturas que el jefe ya había sacado, como los globos de Nosk alado, no le salían a
  quien llegaba después. Ahora las ve y puede golpearlas.
- **Más efectos de jefes que faltaban en una de las pantallas.** El polvo del Rey Vengamosca y de Nosk alado a ras de suelo, los
  golpes de la guadaña de Galien (polvo, sonido y temblor), el sonido de Hu y de los Oblobbles, y el humo y el polvo de los
  saltos de Mawlek.
- **Piezas sueltas en la sala.** La espada del Guerrero del Alma y la cabeza del Príncipe Gris Zote podían verse tiradas
  mientras seguían vivos.
- **La cámara del Falso Caballero y del Campeón Fallido.** A un invitado se le quedaba fija en el centro todo el combate, sin
  ver los bordes de la arena. Ahora le sigue desde que termina la entrada del jefe, también si llega después. Reportado en
  Discord.
- **La larva del Falso Caballero y del Campeón Fallido.** En una de las pantallas podía verse torcida, separada del cuerpo.
  Ahora está en el mismo sitio para todos. Reportado en Discord.
- **La pared invisible de la segunda pelea con Hornet.** En el Límite del Reino, quien esperaba arriba mientras su compañero
  peleaba se quedaba de pie en el aire y no podía bajar a ayudarle ni a revivirlo. Ahora puede entrar; una vez dentro, no se
  sale hasta que acabe la pelea. Reportado en Discord.
- **«Compartir objetos» avisa de lo que hace.** Al activarlo a mitad de partida, un mensaje explica que cuenta lo que se
  recoja desde ese momento y cómo puede tu amigo recibir lo que ya tenías. Reportado en Discord.

## 0.62.0

- **Paredes del Coliseo que se podían atravesar.** Quien entraba o volvía con la prueba ya empezada no tenía las paredes
  de los lados (ni el techo, en las dos primeras pruebas): no las veía y pasaba a través de ellas. Ahora están para
  todos, y quien sigue fuera puede entrar aunque estén cerradas, pero no volver a salir. Reportado en Discord.
- **Paredes del Coliseo que te pasaban por encima.** En el PC de un invitado, un tirón o datos perdidos justo al cerrarse
  podían hacer que la pared saltara por encima de tu caballero y te dejara fuera. Ahora siempre te empuja, como en el
  juego original.
- **Logros de terminar el juego.** Tras los créditos se volvía directamente al banco, sin pasar por la pantalla de juego
  completado, que es la que da el logro de completar el juego, los de velocidad y los de Alma de Acero, y desbloquea ese
  modo. Ahora se ve antes de volver. Si ya terminaste el juego, termínalo una vez más para recibirlos. Reportado en
  Discord.
- **Diario vacío tras el final.** Después de los créditos, la lista del Diario del cazador podía quedarse en blanco hasta
  reiniciar el juego. Reportado en Discord.
- **Rayos de la Radiancia encendidos de más.** Si la Radiancia pasaba de un PC a otro en pleno ataque de rayos (al caer un
  jugador o abrir la pausa), una ráfaga podía quedarse encendida, haciendo daño, junto a las siguientes. Ahora sigue por
  donde iba y se apaga a su hora. Reportado en Discord.
- **Rayos de la Radiancia que apuntaban distinto en cada pantalla.** En las ráfagas de los ojos, un jugador veía los rayos
  en una dirección y su compañero en otra. Ahora apuntan igual para todos.
- **Menú de pausa bloqueado durante un combate.** Si la escena de entrada de un jefe pasaba de un PC a otro a la mitad, un
  jugador podía quedarse sin poder abrir la pausa en todo el combate. Visto con la Radiancia Absoluta.
- **Menos avisos falsos del antivirus con el instalador.** Varios antivirus lo tomaban por un programa peligroso por error.
  Ahora es más ligero y hace lo mismo que antes. Alguno todavía puede avisar por error con una versión nueva.

## 0.61.0

- **Nuevo: cualquiera puede hostear el mundo cuando no está el anfitrión de siempre.** Mientras juegas como invitado,
  el mod guarda una copia del mundo en tu PC. Si tu anfitrión no puede jugar, abre «Hostear»: la copia está en tu lista
  como «Copia de» y su nombre y la hosteas como cualquier mundo, con tu personaje y el de los demás. Cuando el
  anfitrión de siempre vuelve y entra contigo, recupera su personaje y todo lo que jugaron, y la próxima vez lo hostea
  él con todo. Si cada uno siguió jugando por su lado, al volver a juntarse se suma lo de los dos: lo que hizo
  cualquiera queda hecho. El anfitrión puede apagarlo con «Copia del mundo para los invitados». Sugerido en Discord.
- **Nuevo: volver al último banco.** Un botón del menú de pausa te lleva al último banco donde descansaste, sin morir y
  sin perder geo. Va solo quien lo pulsa, y los demás ven un aviso. No funciona en peleas, sueños, el Coliseo, el Palacio
  Blanco ni Godhome. Viene apagado: el anfitrión lo activa con «Volver al último banco» en los ajustes de la partida.
  Sugerido en Discord.
- **Arreglado: la tercera prueba del Coliseo de los Insensatos ya no se queda bloqueada.** Después de los dos
  Retorcedores de Almas, los enemigos de la oleada siguiente podían quedarse escondidos para siempre, sin nadie a quien
  matar y con las puertas cerradas. Ahora salen siempre, también si cae el jugador con el que estaban. Reportado en
  Discord.
- **Arreglado: escribir en el chat ya no hace acciones del juego.** Sentado en un banco, la tecla del inventario lo
  abría y la del salto levantaba al caballero. Ahora el juego no lee ninguna tecla con el chat abierto. Reportado en
  Discord.
- **Arreglado: con «Compartir objetos», comprar lo que acaba de comprar tu compañero ya no cuesta geo.** Si tenías la
  tienda abierta cuando él lo compró, la tienda lo seguía ofreciendo y te cobraba otra vez algo que ya tenías. Ahora no
  se cobra y un aviso te dice por qué. Y si los dos compran lo mismo en el mismo momento, solo paga uno. Reportado en
  Discord.
- **Arreglado: la Radiancia ya no se queda quieta para siempre en mitad del combate.** Si pasaba de un jugador a otro
  justo cuando preparaba un hechizo, lo pedía dos veces y se quedaba esperando uno que no llegaba. Ahora sigue atacando
  con normalidad. Reportado en Discord.
- **Mejorado: sin tirones al entrar.** El juego se cortaba un momento cuando un compañero llegaba a tu sala, cuando
  alguien entraba en la partida y al recibir o cambiar una skin. Ahora todo eso se prepara antes o poco a poco, y la
  partida sigue fluida.
- **Mejorado: guardar ya no para el juego del anfitrión.** Con una partida avanzada, cada guardado y cada jugador que
  entraba podían dar un tirón, más largo si el disco estaba ocupado.

## 0.60.1

- **Arreglado: en el sueño del Tirano de Almas, quien se queda fuera puede entrar y quien está dentro ya no puede
  salir.** La barrera de la entrada tomaba el lado equivocado como el de la arena: el que estaba fuera no podía pasar y
  el de dentro salía andando, así que el grupo acababa repartido a los dos lados y nadie podía revivir al caído.
  Ahora la barrera deja pasar hacia dentro, como en el resto de jefes. Reportado en Discord.
- **Arreglado: la barra de vida de la segunda fase del Tirano de Almas lleva su nombre.** Decía «Maestro de Almas».
- **Arreglado: Markoth ya no se queda quieto en el aire ni desaparece en mitad del combate.** Al pasar de un jugador a
  otro podía quedarse para siempre a mitad de su ataque con el escudo, o salir volando de la arena, donde nadie lo veía
  ni podía pegarle. Ahora sigue atacando y se queda en la arena en todas las pantallas. Reportado en Discord.
- **Arreglado: Galien y los demás guerreros soñadores ya no salen volando de la arena al pasar de un jugador a otro.**
  En el Panteón, el que lo tomaba podía verlo irse fuera de la pantalla y el otro, no encontrarlo. Reportado en Discord.
- **Arreglado: la guadaña de Galien en los Panteones es la misma para todos.** Cada jugador veía una guadaña distinta,
  que lo perseguía solo a él, y uno podía no verla nunca. Ya pasaba bien en su sala del Nido Profundo.
- **Arreglado: hablar con el Forjador de aguijones tras recibir el Aguijón Puro del host ya no deja al caballero
  quieto.** Si un personaje conseguía la cuarta mejora con «Ponerse al nivel del host» o «Compartir objetos», el
  Forjador seguía en su cabaña y, al hablarle, se abría un cuadro de diálogo vacío que no se cerraba. Ahora se va de su
  cabaña, como tras su última mejora; si ya estás dentro, al hablarle se despide y se va. Los personajes que ya estaban así se arreglan al cargar el mundo. Reportado en
  Discord.
- **Arreglado: tras comprar el Aguijón Puro, el cursor del inventario vuelve a funcionar.** Si la mejora de un
  compañero llegaba mientras comprabas la tuya, el aguijón se quedaba con una mejora de más. La charla del Forjador se
  colgaba, y el inventario salía sin cursor ni descripciones y dibujaba el aguijón viejo. Ahora el aguijón se queda en
  el Aguijón Puro, y los personajes que ya tenían la mejora de más se arreglan al cargar el mundo. Reportado en
  Discord.

## 0.60.0

- **Arreglado: la Madre Gruz vuelve a hacer daño a todos con tres jugadores o más.** Si pasaba de un jugador a otro
  antes de despertar, podía despertar sin hacer daño más que a quien la movía, y a veces a nadie. Lo mismo podía pasar
  con cualquier enemigo que golpea con una pieza aparte. Ahora sus golpes llegan en todas las pantallas. Reportado en
  Discord.
- **Arreglado: las rejas se abren al terminar la pelea con la Madre Gruz.** Al morir ella, una reja podía desaparecer y
  la otra quedarse cerrada para siempre, y nadie podía salir de la arena por ese lado. Ahora las dos se abren al morir
  sus crías, como en el juego, en todas las pantallas. Reportado en Discord.
- **Arreglado: los enemigos que se inflan en los Canales Reales dañan y reciben golpes igual en todas las pantallas.**
  Una vez inflado, en la pantalla de quien no lo movía seguía siendo pequeño al tocarlo: solo dañaba y recibía golpes
  justo en el centro, así que parecía no hacer daño y aguantaba muchos más golpes. Ahora tiene el mismo tamaño para
  todos. Reportado en Discord.
- **Arreglado: cruzar una reja cerrada para ayudar ya no te hace caer en el suelo.** Si un compañero de fuera entraba
  en una arena cuya reja encaja en una ranura del suelo, podía caer en ella. Ahora la ranura queda tapada mientras
  cruza.
- **Arreglado: «Repetir jefe» contra la Madre Gruz te devuelve por una puerta normal.** Tras la revancha todos
  volvían por un pasadizo escondido bajo su arena, y la pantalla se quedaba negra hasta salir de él. Ahora se vuelve
  por la puerta lateral de la sala.

## 0.59.0

- **Nuevo: curar al compañero con Focus.** Un ajuste del host (en *Caer y revivir*): mantén Focus pegado a un compañero
  herido y la máscara va a él en vez de a ti. Gasta el mismo alma que curarte y se ve y suena igual; tu compañero ve
  llenarse su máscara y un aviso. Si sigues manteniéndolo, lo sigues curando hasta que esté lleno. Para curarte tú,
  apártate de él. Viene desactivado. Lo pidió un jugador.
- **Arreglado: el compañero ya no flota ni se hunde en los ascensores de la Ciudad de las Lágrimas.** Con una conexión
  lenta, quien no llevaba el ascensor veía a su compañero flotando en mitad de la cabina al bajar o metido bajo el
  suelo al subir. Ahora se le ve de pie en el suelo del ascensor durante todo el recorrido, en las dos pantallas. Lo
  reportaron en Discord y en GitHub.
- **Arreglado: la sombra de un compañero se ve igual en todas las pantallas.** Antes cada uno veía la sombra en un sitio
  distinto y atacándolo a él: tus golpes no se veían en la pantalla del dueño, a veces te pegaba algo que los demás no
  veían y, al matarla, en su pantalla desaparecía de golpe. Ahora la sombra la mueve un solo jugador (su dueño, si está
  en la sala) y los demás la ven en el mismo sitio y haciendo lo mismo, con los golpes de todos quitándole vida y su
  muerte a la vista. Lo reportaron en GitHub.
- **Arreglado: Oro y Mato ya no se quedan a medias en el Panteón del Maestro.** Si cada jugador le pegaba a un hermano
  distinto, cuando caía uno el otro podía quedarse quieto para siempre esperando a su hermano, y el combate no
  terminaba. Ahora los dos hermanos pelean siempre coordinados y el combate acaba con la reverencia, como en el juego.
  Lo reportaron en Discord.
- **Arreglado: el menú Multijugador ya no va a tirones con la sala de espera abierta.** Al hostear o unirse desde el
  menú del título, la sala de espera bajaba mucho los FPS (a unos 45 en un PC rápido y menos en otros). Ahora el menú va
  igual de fluido con la sala abierta que sin ella. Lo reportaron en GitHub.
- **Arreglado: una skin grande ya no dispara el ping mientras llega.** Con una conexión lenta, la skin de un compañero
  (las de CustomKnight pesan hasta 25 MB) llenaba la subida del host durante minutos y el ping de todos pasaba de 400
  ms a más de un segundo. Ahora la skin va solo con la conexión que sobra: el ping se queda casi igual y la skin tarda
  lo que permita la conexión. Lo reportaron en GitHub.
- **Arreglado: en el sueño del Tirano de Almas ya se puede bajar a la segunda fase a revivir a un compañero.** Si alguien
  caía y los demás se quedaban arriba cuando el jefe rompía el suelo, las barreras de la segunda fase no los dejaban
  bajar, y el caído quedaba abajo sin que nadie pudiera levantarlo. Ahora quien está encima cae dentro de la arena,
  como en las demás. Lo reportaron en Discord.
- **Arreglado: quien cae sobre una plataforma que gira con pinchos ya se puede revivir.** En la Cumbre de Cristal, el
  cuerpo se quedaba sobre la plataforma y quien subía a revivirlo la hacía girar y se pinchaba. Ahora el cuerpo queda en
  el último sitio seguro, como al caer en pinchos. Lo reportaron en Discord.
- **Arreglado: la batalla del Guerrero de Alma que guarda el Alma de Sombra ya no se termina sola.** Si un jugador moría
  (con revivir apagado) y volvía a la sala con la batalla en marcha, su juego la daba por ganada y se la terminaba a
  todos: las puertas se abrían con el Guerrero vivo y se podía salir andando. Ahora quien vuelve entra en la batalla tal
  como va. Lo reportaron en Discord.
- **Arreglado: el Vaso Puro ya no se hunde en el suelo ni muere solo.** En el Hogar de los Dioses, al pasar el jefe del
  juego de un jugador al del otro podía caer a través del suelo: desaparecía, volvía con solo el aguijón asomando del
  suelo y moría al momento sin que nadie lo venciera. Ahora se queda en el suelo todo el combate. Lo reportaron en
  Discord.
- **Arreglado: el mod ya no da un tirón al entrar en una sala.** Al entrar en una sala (o al aparecer un jefe del
  panteón) el mod buscaba de golpe por toda la sala puertas, paredes, hierba y personajes, y en un PC lento eso
  congelaba el juego una décima de segundo o más. Ahora la búsqueda se reparte en unos pocos frames y se hace una sola
  vez para todos los que la necesitan, así que el juego ya no se traba. Además, el mod ya no crea memoria nueva en cada
  frame mientras juegas, lo que hacía que el juego parara más a menudo a limpiarla, y el host ya no da un tirón cada 30
  segundos al llegarle el personaje de un invitado: se lee y se guarda en segundo plano. Lo reportaron en Discord.
- **Arreglado: el aviso de «caído» ya no tapa el de ping alto.** Los dos salían en el mismo sitio arriba de la
  pantalla; ahora el aviso de conexión baja mientras se ve el de caído.

## 0.58.0

- **Nuevo: repetir un jefe.** En la sala original de un jefe que tu grupo ya derrotó (Hornet en Sendero Verde, los
  Señores Mantis, el Maestro de Almas...), la página *Multijugador* del menú de pausa tiene ahora un botón **Repetir
  jefe**, y cualquiera puede pulsarlo, también quien entró tarde y no llegó a pelear con ese jefe. Te lleva a la
  versión del jefe del Salón de los Dioses, en dificultad normal (el primer nivel de las estatuas), y tus compañeros de la misma sala
  que estén libres entran contigo, con un aviso. Tu partida no cambia: el jefe sigue derrotado, no da nada ni marca
  ninguna estatua, y morir dentro no deja sombra ni cuesta geo, como en el Salón de los Dioses. Al acabar (o si
  mueres) todos vuelven a la sala original por la puerta más cercana. Dentro de la revancha, la pausa tiene un botón
  **Salir de la revancha** que te devuelve a la sala original solo a ti (de pie, sin morir) mientras los demás siguen
  peleando. Lo pidió un jugador en Discord.

## 0.57.0

- **Nuevo: «Compartir objetos».** Un ajuste del host (en *Partida*) para que lo que recoge un jugador lo reciban
  también todos los conectados: habilidades y hechizos, amuletos y muescas, llaves, mapas, reliquias, mineral pálido,
  huevos rancios, artes y mejoras del aguijón y fragmentos de máscara y de vasija. El objeto desaparece también de la sala
  de los demás, para que nadie lo cobre dos veces. El geo y la esencia no se comparten, y lo que se gasta (llaves,
  mineral) lo gasta cada uno. Viene desactivado: sin él, cada uno recoge lo suyo, como siempre. Lo pidió un jugador en
  Discord.
- **Nuevo: PvP.** Otro ajuste del host (en *Partida*) para que los jugadores puedan herirse entre ellos en cualquier
  momento, sin retarse a un duelo. Cada golpe del aguijón o de un hechizo quita una máscara, y quien se queda a cero cae
  (o muere, si «Revivir» está desactivado) como con un enemigo. No cuenta contra quien está caído, en pausa, sentado en un
  banco, en una cinemática, cruzando una puerta o reviviendo a alguien. Viene desactivado. El duelo amistoso sigue igual.
- **Nuevo: partidas de hasta 8 jugadores (experimental).** Ahora caben hasta 8 sin que el host tenga que hacer nada.
  Más de 4 es experimental: la red, los menús y la dificultad se pensaron y probaron sobre todo para 4, y cuando entra
  el quinto sale un aviso para todos. Quien prefiera el tope de antes lo baja en *Opciones › Jugadores en tus partidas*. El panel de la esquina muestra 3 compañeros (primero los caídos y los que tienen menos vida) y debajo cuántos más hay, la página
  *Compañeros* de la pausa se pasa de 3 en 3 y la sala de espera los pone de dos en dos. Desde el quinto jugador, cada
  uno suma la mitad de vida extra a jefes y enemigos (si no, con 8 un jefe podía tener 22 veces su vida). En Steam, la
  partida sale como «Coop (N)», sin el «/4».
- **Arreglado: el duelo podía darse por perdido con un golpe que el juego ignoraba.** Un golpe que llegaba durante la
  invulnerabilidad de después de otro contaba como derrota aunque no quitaba vida. Ahora se ignora, como en el juego.
- **Arreglado: el Falso Caballero se quedaba corriendo contra la reja.** Sobre todo con 3 jugadores, a veces se
  deslizaba hasta una pared de la arena y se quedaba ahí en su animación de correr, sin atacar, hasta que alguien lo
  aturdía. Pasaba cuando el control del jefe cambiaba de jugador a mitad de la carrera, o cuando un jugador se quedaba
  fuera de la arena. Ahora deja de correr y sigue peleando. Lo reportó un jugador en Discord.
- **Arreglado: la Madre Gruz no despertaba.** Con varios jugadores podía quedarse dormida e invencible: los golpes y los
  pogos no le hacían nada y tapaba el paso por el Cruce Olvidado. Ahora despierta en cuanto cualquier jugador está a su
  lado y le pega. Lo reportó un jugador en Discord.
- **Arreglado: la reja de la Ciudad dejaba fuera a quien llegaba después.** Si un jugador ponía el Emblema de la Ciudad y
  entraba mientras su compañero estaba en otra sala, la reja caía a su espalda: el compañero la encontraba cerrada, sin
  poder poner su emblema (ya gastado) ni entrar. Ahora la reja sigue abierta hasta que han pasado todos los jugadores de
  la partida. Lo reportó un jugador en Discord.

## 0.56.0

- **Arreglado: Durandoos que andaban de espaldas y se quedaban atascados.** En Sendero Verde, un Durandoo que pasaba
  de la partida de un jugador a la del otro justo al darse la vuelta seguía andando hacia el lado equivocado, de
  espaldas, hasta meterse en la roca y quedarse ahí andando en el sitio. Ahora sigue mirando hacia donde iba y se da la
  vuelta en las paredes y ante otros enemigos como siempre. Vale también para otros enemigos que se dan la vuelta al
  andar.
- **Arreglado: la barra de vida del Rey Vengamosca decía «Coliseo de los Insensatos».** En Sendero Verde (la pelea en
  la que se rescata a Zote) ahora la barra muestra su nombre.
- **Arreglado: el compañero se quedaba con el efecto de curarse.** Si salías de la sala mientras tu compañero se curaba,
  al volver podían seguir los rayos blancos de curarse sobre su cabeza, aunque saltara y corriera. Ahora se van al
  terminar de curarse.
- **Arreglado: el caballero seguía corriendo con la pausa o el chat abiertos.** Si abrías la pausa o el chat corriendo
  o en un dash, el caballero seguía deslizándose a la misma velocidad: con el chat podía cruzar una salida y pasar a la
  sala siguiente, y con la pausa cruzaba la salida sin cambiar de sala y caía al vacío para siempre. Ahora se queda
  quieto, como en los menús del juego. Si al pausar va cayendo por una salida de abajo, la pausa se cierra sola y llega
  a la sala siguiente.

## 0.55.0

- **Arreglado: llamas de Grimm atascadas tras vencerlo.** En la misión de la Compañía el contador de llamas es del mundo y, si una llama se contaba dos veces, pasaba de 3: el amuleto Grimmchild mostraba sus tres llamas vacías, el mapa no mostraba ninguna y en la carpa no pasaba nada. Ahora el anfitrión mantiene el contador igual a las llamas cobradas de verdad en la fase, y también repara los mundos que ya se atascaron.
- **Vida de los jefes 1,75×**: nuevo valor en la opción *Vida de los jefes*, entre 1,5× y 2×.
- **Arreglado: enemigos vivos para quien entraba después.** Si un jugador limpiaba una sala solo, el compañero que
  entraba luego seguía viendo esos enemigos: le pegaban, no se les podía matar y a los pocos segundos desaparecían a
  mitad de pelea. Ahora quien entra encuentra la sala como la dejó el otro.
- **Arreglado: Saltarines quietos.** En el Borde del Reino, un Saltarín (y otros enemigos que despiertan al acercarse,
  como las moscas de allí) podía quedarse congelado para siempre justo al tocarlo o pegarle, si antes había estado cerca
  el compañero. Ahora despierta y sigue saltando. Lo mismo con el Husk Glotón de las casas de la Ciudad de las Lágrimas.
  Los enemigos que esperan tocar el suelo (como el Saltarín gigante a mitad de salto) ya no pueden quedarse parados
  cuando pasan del juego del compañero al tuyo.
- **Arreglado: el ascensor de la Ciudad de las Lágrimas te hundía en el suelo.** Si el compañero bajaba en un ascensor
  encima de ti (por ejemplo, después de meterte debajo con un dash), te empujaba a través del suelo. Ahora choca contigo
  y vuelve a subir, como en el juego, para los dos.
- **Arreglado: suelos que no se rompían con el Desolate Dive.** En el Borde del Reino, si los dos caían en picado casi a
  la vez, el suelo se rompía para uno y seguía entero para el otro. Además, el picado del compañero ya no ablanda un
  momento esos suelos bajo tus pies.
- **Arreglado: entrar en una prueba del Coliseo ya empezada.** Quien entraba en la arena con la prueba en marcha (por la
  reja, o al volver después de morir) no veía el techo ni las paredes donde se habían movido: podía subir a través de un
  techo que para el otro era sólido, y los enemigos que movía su juego lo atravesaban. Además, si había salido y volvía,
  un enemigo de la oleada podía desaparecer para los dos y la oleada no terminaba. Ahora encuentra la arena como está.
- **Arreglado: los Necios Robustos sobrevivían a los pinchos del suelo** del Coliseo cuando los movía el juego del compañero.

## 0.54.0

- **Nuevo: actualizar desde el juego.** Cuando sale una versión nueva, Multijugador muestra **Actualizar a la …**: baja
  siempre la última, y solo lo que cambió (del mod, alrededor de 1,5 MB, y de la Modding API si cambia), comprueba que
  viene firmado por el mod y la instala para la próxima vez que abras el juego. Si al unirte el host tiene una versión
  más nueva, el aviso te lo dice. Nunca se actualiza solo, y si algo falla (sin conexión, el antivirus bloquea la
  descarga...) tu versión sigue igual. El instalador solo hace falta si Steam actualiza Hollow Knight. Esta 0.54.0
  todavía se instala con el paquete completo; las siguientes ya se pueden poner con el botón.
- **Arreglado: el segundo jugador no podía conseguir el Corazón de Cristal.** Cuando un compañero ya tenía el Corazón
  de Cristal, el puente de su sala ya estaba roto al entrar el otro jugador y no llegaba hasta él. Ahora el puente sigue
  ahí para quien aún no lo tiene, y cada jugador recoge su propio Corazón de Cristal, como la Marca del Rey.
- **Arreglado: Soul Twisters quietos.** En el Santuario de Almas, un Soul Twister podía quedarse quieto, sin moverse ni
  atacar, cuando pasaba a moverlo el PC del otro jugador. Ahora sigue teletransportándose y disparando en todas las
  pantallas.
- **Arreglado: los orbes del Maestro de Almas se duplicaban.** Si moría el jugador cuyo PC movía al Maestro de Almas
  mientras sus orbes giraban, esos orbes se quedaban girando para siempre y en el siguiente giro eran 8. Ahora
  desaparecen para todos y cada giro tiene sus 4 orbes.
- **Arreglado: el Mawlek Incubador dormido, invisible y golpeando.** A veces el Mawlek no despertaba aunque los dos
  jugadores estuvieran a su lado: seguía dormido, sin verse, y golpeaba al que se ponía debajo. Ahora despierta al
  entrar un jugador, y no daña a nadie mientras espera a los demás.
- **Arreglado: un Oblobble atascado arriba del Coliseo.** En la Prueba del Conquistador, si el PC de otro jugador pasaba
  a mover un Oblobble mientras entraba volando en la arena, volvía a subir y podía quedarse atascado por encima, donde
  no se le podía golpear y la oleada no terminaba. Ahora termina de bajar desde donde iba. Esto también evita que otros
  enemigos repitan su ataque cuando cambia el PC que los mueve.
- **Arreglado: aplastadores del Pico de Cristal parados a medio camino tras tirar de la palanca.** Al segundo jugador
  un aplastador se le podía parar abajo, en el pasillo, en vez de arriba en el techo: un bloque oscuro que casi no se
  veía, que golpeaba o cerraba el paso y en el que se rebotaba, mientras el otro jugador veía el camino libre. Ahora se
  paran todos arriba, igual para todos.
- **Arreglado: el Señor Desleal no aparecía.** Si un jugador volvía a su sala (o llegaba tarde) con el combate ya
  empezado, al entrar en la arena la reiniciaba para todos: volvía a esperar a mantis ya vencidas y el Señor Desleal no
  salía nunca, o, si ya estaba peleando, las rejas no se abrían al vencerlo. Ahora quien llega se une a la oleada en
  curso.
- **Arreglado: trampillas del suelo que se veían cerradas pero dejaban pasar.** En arenas cuya entrada es una
  trampilla en el suelo, como la del Señor Desleal, se podía caer por ella y salir aunque estuviera cerrada. Ahora frena
  como en el juego.

## 0.53.4

- **Arreglado: el mundo perdía progreso cuando un invitado salía de la partida.** A veces, al salir un invitado al menú
  principal, parte del progreso del mundo volvía a como estaba al empezar y se guardaba así: la tienda de Sly y la de
  Iselda cerradas otra vez, estaciones del ciervo por abrir, puertas y jefes como si nada. No pasaba siempre, por eso
  era difícil de ver. Ya no pasa, y un invitado que sale tampoco puede dejar su personaje en blanco.
- **Arreglado: el segundo jugador no podía conseguir la Marca del Rey.** Cuando un compañero ya tenía la Marca del Rey,
  al otro lo sacaba de su sala nada más entrar: le pasaba el derrumbe de después de recogerla, sin la Marca, y el camino
  quedaba bloqueado. Ahora cada jugador recoge su propia Marca del Rey, como cualquier otro objeto.

## 0.53.2

- **Arreglado: atascado al hablar con el Pequeño Tonto del Coliseo mientras un compañero entraba en una prueba.** Si tu
  compañero aceptaba una prueba mientras tú hablabas con el Pequeño Tonto (por ejemplo, pagándole para abrir otra), la
  charla se cortaba a medias: el cuadro se quedaba en pantalla, sin HUD, y tu caballero sin poder moverse. Ahora la
  charla sigue normal y la reja se abre igual. Lo mismo vale para cualquier personaje con el que estés hablando: lo que
  hace un compañero ya no corta tu conversación.
- **Las pruebas del Coliseo se pagan una vez para todos.** Si cualquiera paga una prueba al Pequeño Tonto, queda abierta
  para todos: su cartel se suelta también en la pantalla de los demás y pueden aceptarla sin volver a pagar. Lo que
  alguien ya hubiera pagado antes de esta versión también cuenta para todos. Ganar cada prueba y su recompensa siguen
  siendo de cada uno.
- **«Desatascar» deja al personaje listo para hablar otra vez.** Si cierra un cuadro que se quedó en pantalla, también
  quita el nombre del personaje y puedes volver a hablarle sin salir de la sala.

## 0.53.1

- **Arreglado: el marco vacío del sí/no en pantalla cuando un compañero paga un peaje.** Cuando otro jugador usaba una
  máquina de peaje (como el banco del Abismo Antiguo), a ti te salía el marco del cuadro de sí/no, sin texto, y se
  quedaba en pantalla. Ahora la pregunta solo la ve quien paga; tu caballero tampoco se gira ni mira hacia arriba.
- **«Desatascar» cierra un cuadro que se quedó en pantalla.** Si un cuadro de diálogo o una pregunta de sí/no se queda
  abierta sin que nada la cierre, *Desatascar* (panel Multijugador de la pausa, página *Compañeros*) la cierra y te
  devuelve el control y la pausa, sin tener que reiniciar el juego. Si no hay ninguno, te lleva al último suelo seguro,
  como siempre.

## 0.53.0

- **Nuevo: sala de espera.** Al elegir un mundo en *Hostear un mundo* ya no se carga de golpe: se abre una sala donde el
  host ve el código (oculto hasta pulsar *Mostrar código*), su IP, quién entró, el ping de cada uno y quién está listo, y
  puede cambiar los ajustes de la partida antes de empezar. Los amigos entran con la dirección y el código (o por Steam)
  y pulsan *Estoy listo*. Cuando el host pulsa *Empezar* (si alguien no está listo, avisa una vez y empieza a la segunda
  pulsación), carga el mundo y cada invitado lo recibe en cuanto el host está jugando. *Volver* cierra la sala para el
  host y saca de ella al invitado. Si te unes por Steam con el menú cerrado, la sala se abre sola.
- **Entrar después, igual que antes:** con la partida empezada se sigue entrando con el mismo código; la sala avisa de
  que ya empezó y entras directo al mundo del host.
- **Menú Multijugador ordenado:** el cartel de Discord ya no tapa *Volver*. Las opciones de este PC (buscar
  actualizaciones, volumen de revivir y partidas por Steam) pasan a su propia página, *Opciones*, junto a *Reportar un
  problema*.
- **Barras de vida más sencillas:** la de los jefes y las de los enemigos son ahora una línea fina clara sobre fondo
  oscuro, en el blanco de las máscaras, en vez del rojo con marco gris. El nombre del jefe va en el mismo blanco.
- **Nuevo: copias de seguridad desde el menú.** Cada mundo de *Hostear un mundo* tiene el botón *Copias*: la lista de
  copias del mundo, y en cada una quién hay y qué lleva cada personaje (tiempo, máscaras, vasijas, aguijón, habilidades,
  amuletos y geo), marcando el que tenía más que ahora. Desde ahí se restaura **el mundo entero** o **solo el personaje
  de un amigo**, sin tocar archivos. Antes de restaurar se guarda lo de ahora, así que se puede deshacer.
- **Ningún personaje se pierde:** si un amigo llega con menos progreso del que tenía guardado (menos máscaras,
  habilidades, amuletos o tiempo jugado), el host hace antes una copia de rescate con el personaje anterior y le avisa
  en pantalla de dónde está.
- **Más copias:** se guardan las 10 últimas veces que se abrió el mundo y, además, una por día de los 10 días
  anteriores. Antes eran solo las 5 últimas, y abriendo el mundo varias veces seguidas se borraba la buena.
- **El mundo se guarda al cerrar el juego** también cuando el host juega solo. Antes se perdía lo hecho desde el último
  guardado automático, hasta 2 minutos.
- El registro dice qué lleva cada personaje al entrar y al guardarse, para que un reporte muestre cuándo se perdió algo.
- Protocolo de red 6 (todos necesitan la misma versión): mensajes de la sala.

## 0.52.2

- **Espíritu Vengativo para todos:** cuando un jugador recogía el hechizo de la chamana del Montículo Ancestral, a los
  demás les decía que ya lo tenían y no se lo daba. Ahora cada uno lo consigue por su cuenta. Quien se quedó sin él lo
  recupera al entrar al mundo: la chamana vuelve a invocarlo.
- **Grimmchild ya no aparece al empezar:** todo jugador que entraba a un mundo recibía el amuleto Grimmchild nada más
  llegar, antes de encender el Farol de la Pesadilla. A quien lo tenga así se le quita al entrar al mundo (si lo llevaba
  equipado, se desequipa). Se sigue dando a los compañeros cuando alguien lo recibe de Grimm.
- **Página de amuletos:** quien recibía Grimmchild de un compañero, sin tener otro amuleto, ahora ve la página de
  amuletos del inventario (también quien ya lo tenía así, al entrar al mundo).

## 0.52.0

- **Color de la capa:** cada jugador puede elegir el color de su capa en *Pausa › Multijugador › Tu caballero*, para que los caballeros no se confundan en combate. Hay 15 colores, cada uno con cinco tonos, de muy
  oscuro a muy claro; en el menú cada opción se ve en su color. Lo ven todos, también tú, y la máscara queda como en el
  juego. Con una skin puesta se ve la skin. El README tiene una guía corta del color de la capa y las skins.
- **Menú Multijugador de la pausa reordenado:** más aire entre bloques, la letra del mismo tamaño en todas las páginas
  y las listas (jugadores, compañeros, ajustes) alineadas a la izquierda para que se lean de un vistazo. Cada ajuste es un botón con su valor que cambia al pulsarlo, y los ajustes de la
  partida van por grupos (vida y dificultad, caer y revivir, pantalla, mapa, viajes y partida). *Skin y sonido* pasa a
  llamarse *Tu caballero*.
- **Duelo amistoso:** reta a un compañero de tu sala desde *Pausa › Multijugador › Compañeros* con su botón **Duelo**;
  él acepta en el mismo sitio. Durante el duelo, el aguijón y los hechizos de cada uno le quitan una máscara al otro.
  Nadie cae ni muere: pierde quien se quedaría a cero, y al acabar cada uno recupera las máscaras que perdió. Termina
  también si se separan, si uno cae por otra cosa o si cualquiera pulsa **Terminar duelo**. No se puede en las peleas
  de la Ciudad de los dioses. Mientras dura, un letrero arriba en el centro lo recuerda (y también un reto sin
  contestar, con los segundos que le quedan).
- **El chat se abre con Enter**, como en la mayoría de juegos, en lugar de la T, que la usa el juego.
- **Aviso si alguien entra como personaje nuevo:** si un jugador entra en un mundo que ya tiene personajes guardados y
  empieza de cero (casi siempre porque cambió de PC, reinstaló el juego o borró su carpeta de datos), el host ve un
  aviso. Su personaje anterior sigue guardado en el mundo.
- **Detección de desincronía:** mientras juegan, cada PC comprueba en silencio que la sala se vea igual para todos
  (qué enemigos siguen vivos, palancas, muros, cofres y el progreso de la historia). Si algo difiere durante unos
  segundos, el anfitrión apunta en el registro qué elemento es, para poder rastrear un problema a partir de un reporte.
  Solo escribe en el registro: no cambia tu partida ni muestra nada en pantalla.
- **El registro avisa si falta algo del juego:** al arrancar, el mod comprueba que el juego tiene todo lo que usa y,
  si falta algo (por ejemplo, tras una actualización del juego), lo escribe en el registro con su nombre.
- **Enemigos más fiables al cambiar de sala:** cuando quien controla a un enemigo cambia varias veces seguidas (gente
  entrando y saliendo de la sala en plena pelea), un aviso viejo que llegaba tarde ya no puede devolver el enemigo a
  quien ya se fue.

## 0.50.0

- **Los problemas se avisan en Discord:** *Multijugador › Reportar un problema* ahora lleva al
  [servidor de Discord](https://discord.gg/xAa9xr9P8h): el botón **Reportar en Discord** abre el servidor y una carpeta
  con una copia limpia de tu registro (sin carpeta de usuario, nombres, IP ni códigos de partida), lista para adjuntarla
  al formulario de `#bug-reports`. El servidor está en inglés.
- **Únete al Discord** desde el menú *Multijugador*: ayuda, gente con quien jugar y un aviso cuando sale una versión.
- **El instalador también tiene un botón «Únete al Discord»**, junto a *Novedades*.
- **Todo traducido:** los textos de la 0.48 y la 0.49 (llaves, puertas, objetos, la opción de vida del grupo) ya salen en todos los idiomas, y los nombres de llaves y zonas son los oficiales del juego.
- **Registro depurado:** más limpio y fácil de compartir en un reporte.

## 0.49.1

- **El tranvía ya no deja a nadie bloqueado:** si usabas el llamador de una estación después de que un compañero hubiera
  llamado al tranvía, o una consola de dentro mientras él viajaba o la estaba usando, tu caballero se quedaba quieto para
  siempre y había que cerrar el juego. Ahora recuperas el control enseguida, y el llamador deja de ofrecerse cuando el
  tranvía ya está en la estación.
- **El tranvía va y viene igual para todos:** si un compañero se va en él mientras tú esperas en la estación, lo ves
  cerrar la puerta e irse, y puedes volver a llamarlo. Si llega a la estación donde estás, lo ves llegar. Y si estás
  dentro cuando alguien lo llama desde otra estación, viajas con él.

## 0.49.0

- **Las misiones son de un solo mundo, como en el juego:** cuando alguien rescata a Bretta o a Sly, quedan rescatados
  para todos (su casa y la tienda de Sly se abren para el grupo). Cuando Quirrel, Cloth, Tiso, Zote, Cornifer o Hornet
  cambian de sitio o se van, lo hacen para todos. Antes cada uno tenía que repetirlo y veía el mundo distinto al de sus
  compañeros. Lo que ya habías hecho con una versión anterior pasa al mundo al volver a unirte.
- **La Flor delicada es una misión del grupo:** basta con que uno la entregue; después cada jugador habla con la doliente
  y recibe su propia recompensa.
- **Ves lo que les cuentan a tus compañeros:** cuando un compañero de tu sala habla con un personaje, su conversación sale
  en un recuadro abajo, página a página, sin que te quedes quieto. Así nadie se pierde la historia. Si la viste, cuenta
  como oída: cuando hables tú con ese personaje no te la repite y te cuenta lo siguiente. Quien no estaba la oye entera.
  Tus elecciones (no pagar, rechazar el banco…) siguen siendo tuyas.
- Siguen siendo de cada uno las compras, el banco, los amuletos, las mejoras del aguijón (también el destino del
  Forjaguijones, para que nadie se quede sin las suyas), la esencia y las recompensas de la Vidente y del Padre de las
  larvas.
- **Quirrel está donde lo ven tus compañeros:** cuando entras en una sala donde un compañero ya lo encontró, sigue ahí
  para ti mientras él esté dentro. En la Estación de la Reina el que llegaba segundo ya no lo veía. Y donde Quirrel se va
  al conseguir una habilidad (la Garra de Mantis en Sendero Verde y en la Estación, el Corazón de Cristal en el Pico de
  Cristal), se va en cuanto alguien del grupo la tiene, igual para todos; antes uno lo veía y el otro no.
- **Hollow Knight, de la segunda vez en adelante:** cuando ya se había soltado antes, el combate empieza al entrar en su
  arena. Empezaba solo para quien entraba: en los demás PC seguía colgado, y a quien entraba se le desaparecía tras el
  rugido. Ahora espera a que estén todos dentro y empieza para todos a la vez, como con los demás jefes.
- **Los jefes ya no se vuelven más fáciles al caer alguien:** un compañero caído sigue contando para la vida extra, así
  que los demás siguen quitando lo mismo con cada golpe; la idea es levantarlo y seguir pegando juntos. Antes, con dos
  jugadores y los ajustes por defecto, el que quedaba en pie quitaba 1,5 veces más.
- **Ajuste nuevo del host, «Vida extra igual para toda la partida» (activado por defecto):** cuentan todos los jugadores,
  estén donde estén, así que la vida de jefes y enemigos y el daño de cada golpe son siempre los mismos. Si lo apagas,
  cuentan solo los compañeros de tu sala, como antes.
- La tabla de ajustes del README decía que la pausa paraba el juego por defecto; desde la 0.47.0 no.
- **La pausa ya no protege en los mundos de antes:** en los mundos creados con una versión anterior a la 0.47.0, «La pausa
  para el juego» se había quedado en Sí aunque el host nunca lo eligiera, y pausar en pleno combate seguía dejando a salvo.
  Ahora esos mundos usan el valor por defecto (No); si el host prefiere que la pausa pare el juego, lo vuelve a elegir en
  los ajustes y se respeta.
- **HUD perdido al cambiar de sala a mitad de una conversación:** si el juego te llevaba a otra sala mientras hablabas con
  un personaje (ir con el anfitrión, entrar juntos a un sueño o a un Panteón), se quedaba en pantalla el marco vacío del
  diálogo y el HUD no volvía. Ahora el cuadro se cierra y vuelven el HUD, la pausa y el control.
- **Invisible y sin HUD tras ir a otra sala:** si el juego te llevaba mientras algo de la sala te tenía oculto (por ejemplo,
  atrapado en el banco trampa de la Aldea Distante), llegabas invisible y sin HUD. Ahora vuelven los dos en cuanto tienes
  el control.
- **Banco trampa de la Aldea Distante:** tras forcejear, los demás te ven colgado en la telaraña de la guarida de abajo,
  como tú, en vez de desaparecer hasta que la rompes.
- **Xero:** al morir en el PC de un compañero, sus espadas ya no dejan un error en el registro del tuyo.
- **Arenas de oleadas a medias:** si salías de una arena a mitad del combate (yendo con un compañero, recargando la
  sala) y volvías sin descansar, una oleada podía esperar para siempre a enemigos que no salían (por ejemplo, en los
  Jardines de la Reina). Ahora la arena empieza de cero, como al morir.
- **Salir de la partida es más seguro:** si la red tarda en cerrarse, ya no se cierra a medias mientras aún se está usando.

## 0.48.0

- **Las puertas que se abren con una llave se ven abrir en todos:** cuando un compañero pone el Emblema de la Ciudad, usa
  una llave simple (la puerta de Jiji, la alcantarilla de la Ciudad, la Casa del Placer, el ataúd de la Pila de Basura),
  la Llave Elegante o la Llave del Amor, los que están en la sala ven la puerta abrirse como él. Antes solo se abría en su
  pantalla y los demás la seguían viendo cerrada hasta salir y volver a entrar.
- **La llave se gasta en todos:** si un compañero abre una puerta, a ti también se te gasta esa llave, como si la hubieras
  usado. Así nadie acaba con llaves de más. Si no tenías ninguna llave simple, la próxima que consigas ya estará gastada;
  el emblema, la Llave Elegante o la del Amor que consigas después de abrirse su puerta se gastan al momento. Un aviso te
  dice qué pasó.
- **La reja de la Ciudad espera a todos:** se cierra a la espalda cuando han pasado todos los que están en la sala, y a la
  vez en todas las pantallas. Antes caía en cuanto pasaba el primero y el que se quedaba fuera no podía entrar por ahí.

## 0.47.1

- **Enemigos, sombras y cambios de sala otra vez en orden:** desde la 0.46.0, a veces un enemigo se quedaba quieto al
  cambiar quién manda en la sala, lo que un invitado hacía al entrar en otra sala llegaba a los jugadores de la sala de
  antes, y al unirte no veías las sombras que ya había. Todo lo de la partida vuelve a ir por una sola cola ordenada; el
  hilo de red de la 0.46.0 se queda.
- **La conexión aguanta mejor un error raro:** un paquete defectuoso ya no puede corromper mensajes posteriores, y un
  fallo puntual en el hilo de red ya no deja al host abierto sin aceptar a nadie.
- **El código de partida ya no aparece en pantalla al abrirla** (sigue en *Pausa › Multijugador*, oculto hasta que lo
  muestras), **y ni el código ni las IP van a `ModLog.txt`**, que es lo que adjuntas en un issue.
- **Un golpe a un cristal del Cazador de Cristal durante un cambio de dueño** ya no se pierde.
- **Mensajes rápidos con mando: ahora L3 o R3 y después el stick derecho.** Inclinar el stick derecho sin más ya no envía
  nada, así no salen sin querer. Tienes 2 segundos para elegir; pulsar L3 o R3 otra vez cancela. En el teclado, igual (1 a 4).

## 0.47.0

- **Pausa online sin invulnerabilidad (por defecto):** *La pausa para el juego* pasa a **No** por defecto en cooperativo:
  abrir el menú de pausa ya no detiene el tiempo ni te protege de enemigos y jefes. Si caes o mueres con la pausa abierta,
  el menú se cierra solo para no tapar la caída ni la pantalla de revivir.
- **Código de partida e IP ocultos por defecto:** en *Pausa › Multijugador*, tanto tu IP como el código de la partida salen
  ocultos por defecto con botones para mostrarlos u ocultarlos (*Copiar código* sigue funcionando sin revelarlo en pantalla).
- **Cazador de Cristal y Guardián de Cristal:** los cristales clavados del Cazador de Cristal ahora se sincronizan bien en
  todos los PCs y cualquier jugador puede devolverlos o romperlos con el aguijón o hechizos; las torretas láser del Guardián
  de Cristal ya no se quedan atascadas al cambiar de dueño.
- **Bloqueo al leer la mente con el Aguijón Onírico:** si otro jugador rompe o desactiva el objeto al que estabas leyendo
  la mente (como el tarro de una larva), el cuadro se cierra limpiamente y devuelve el control en lugar de dejarte
  congelado y sin poder pausar.

## 0.46.0

- **Hilo dedicado de red** (#17, #29): el cifrado, los acuses, los reenvíos, el latido, las transferencias grandes y el
  envío ahora corren en su propio hilo en segundo plano en lugar del hilo principal de Unity. Las cargas largas de sala,
  los tirones o cambiar de ventana ya no congelan la conexión ni provocan falsos avisos de silencio, y el host tiene
  menos carga por frame.
- **4 canales fiables independientes**: combate (golpes, vida y eventos de enemigos, revivir, sombras), mundo (sesión,
  cambios de sala, palancas, progreso compartido), social (chat, pings, marcas del mapa, metadatos de skins) y datos
  grandes (mundo al unirse y skins) viajan ahora por canales separados y ordenados por prioridad. Un trozo perdido de
  skin o del mundo ya no retrasa golpes, muertes de enemigos ni cambios de sala.
- **Conexión por Steam**: `SteamNetworkingMessages` lee ahora mensajes por lotes de hasta 64 por llamada directamente
  desde el hilo de red, reduciendo la carga en el frame al jugar por Steam.

## 0.45.1

- **Markoth en el Panteón** (#31): ya no sale volando de su arena cuando lo toma el otro jugador, y recargar la sala
  durante un Panteón ya no deja atrapados a los jugadores tras vencer al jefe (y no se pierden las ataduras).
- **La aguja de Hornet**: ya no se ve estirada ni con el hilo a destiempo en el PC del compañero, el hilo ya no se queda
  sin desaparecer, y Hornet ya no se queda quieta para siempre si cambia de PC con la aguja en el aire.
- **Revancha tras caer todos**: al volver a la sala de un jefe donde cayeron todos, el combate espera a que lleguen los
  demás (hasta 60 s) en vez de empezar con el primero que entra.
- **Madre Gruz**: ya no se queda sin hacer daño a nadie si pasa a otro PC justo al despertar.
- **Caballero musgoso**: ya se le puede hacer pogo, y se nota el retroceso al pegarle, también desde el PC que no lo
  mueve.
- **Ponerse al nivel del host**: ahora también da los mapas, la pluma, los alfileres y marcadores, las llaves y objetos
  (farol, pase del tranvía...), los amuletos frágiles irrompibles, el Alma de Rey o el Corazón del Vacío y la esencia.
- **Cortes de red** (#29): la conexión espera hasta 30 s (antes 20) antes de cortarse, envía menos mientras está caída
  y se recupera antes al volver. Reconectar ya no da un tirón al cargar la skin del compañero.

## 0.44.0

- **Panteones juntos**: al empezar un Panteón, todos entran por la sala de entrada (con el texto del Buscador de Dioses) y
  nadie pasa al primer jefe hasta que los demás terminan la suya. Antes el compañero llegaba solo al primer jefe y
  peleaba sin el otro.
- **Campeón Fallido en un Panteón** (#28): al vencerlo, el compañero ya no vuelve al Atrio; el Panteón sigue para todos.
- **Jefes de los Panteones iguales en todos los PCs**: los Señores Mantis salen al llegar juntos; las medusas pequeñas de
  Uumuu salen en todos los PCs y reventarlas desde cualquiera le quita el escudo; el escudo de Markoth ataca en todos y lo
  ve también quien llega después; la Nosk alada se transforma cuando están todos (una sola Nosk y nadie cae fuera de la
  arena), y las espadas de Xero siguen atacando cuando pasa a moverlo otro PC.
- **Tajos cortos**: los ataques muy rápidos de algunos jefes (el Caballero Colmena) ahora golpean también al jugador que
  no mueve al jefe.
- **Microcortes de la red** (#29): un corte corto ya no echa a nadie de la partida; la conexión espera hasta 20 s y al
  volver se pone al día. Un aviso arriba en el centro dice si el ping está alto o la conexión va mal, y «Conexión
  recuperada» al volver.
- **Reportar un problema, dentro del juego**: enseña los pasos en el propio menú, con botones para copiar el registro,
  abrir el *issue* en GitHub con la versión y un resumen ya puestos, y abrir la carpeta con una copia del registro sin tus
  datos personales, para arrastrarla si el texto no cabe.
- **El dash del compañero** (#30): se ve igual que en su pantalla. Antes dejaba siempre hojas y una salpicadura blanca,
  aunque no hubiera hierba ni agua.

## 0.43.0

- **macOS** (probado por la comunidad): instalador y paquete para Mac, aportados por
  [Liam Murray](https://github.com/Lermatroid). Los jugadores de Mac y Windows pueden jugar juntos.
- **Linux nativo (experimental, aún sin probar)**: paquete e instalador para la versión de Linux del juego. Con
  Proton sigue valiendo el paquete de Windows.
- **Reportar un problema**: botón nuevo en el menú *Multijugador* (del título y de la pausa). Abre la página de GitHub
  para crear un issue con la versión y un resumen del registro ya puestos, y copia el registro completo (sin tu
  carpeta de usuario, nombres, IP ni códigos de partida) para que solo tengas que pegarlo.
- **«Abrir la carpeta de los mundos»** arma bien la ruta de la carpeta en todos los sistemas.
- **Final del Hollow Knight**: a veces el Hollow Knight desaparecía al matarlo y no pasaba nada más, así que no se
  podía acabar el juego. Ahora su cuerpo queda siempre en la arena y se puede absorber con Focus para ver el final.
- **Hornet en la última fase**: con el Corazón del Vacío, Hornet aparece siempre para sujetar al Hollow Knight y,
  cuando él se suelta, sale despedida y queda herida en el suelo, en todos los PCs.
- **Recargar la sala del Hollow Knight en pleno combate**: había dos Hollow Knights, uno colgado de las cadenas y otro
  peleando. Ahora quien entra con el combate en marcha lo ve tal como está.
- **Plataformas de la Radiancia**: el invitado podía pisarlas pero no se veían. Ahora se ven en todos los PCs.
- **Final de la Radiancia**: la escena final podía quedarse esperando para siempre. Ahora cada jugador la sigue en su
  PC, puede dar los golpes con su botón y todos ven el final.
- **Marcas del mapa del compañero**: las marcas del host ya no se quedan en la pantalla del invitado al cerrar el mapa.
- **Mensajes rápidos con sus propias teclas**: ahora las teclas **1** a **4** o el **stick derecho**, que el juego no usa.
  Antes eran el botón del mapa rápido más una dirección, y abrir el mapa mientras te movías los enviaba sin querer.
  También se pueden apagar en *Pausa › Multijugador › Skin y sonido › Mensajes rápidos*.

## 0.42.1

- **Final de los Hermanos Sellados**: con el Corazón del Vacío, rematar al Hollow Knight sin usar el aguijón onírico
  llevaba a todos al combate contra la Radiancia. Ahora el combate acaba como jugando solo, y solo el aguijón onírico
  lleva a la Radiancia.
- **Revivir en el combate contra la Radiancia**: quien caía allí volvía a su banco, aunque su compañero estuviera en el
  combate. Ahora se queda caído y su compañero puede levantarlo, como en cualquier otro sueño.

## 0.42.0

La versión más grande hasta ahora: reúne todo lo hecho desde la 0.36.2 (las 0.37 a 0.41 no se publicaron por separado).

**Viajar y jugar juntos**

- **Viajar juntos**: el Portal Onírico lleva también a los compañeros que estén al lado, como el ciervo. El ajuste «Viajar
  juntos en ciervo» pasa a llamarse **«Viajar juntos»**.
- **Estatuas del Salón de los Dioses juntos**: cuando uno elige un nivel, los compañeros libres entran con él al mismo
  combate, vuelven a la estatua al acabar y el nivel queda completado para todos.
- **Reaparecer con el host** (ajuste nuevo, sí por defecto): si caen todos, reaparecen juntos en el banco del host.
- **Expulsar a un jugador** (solo el host, desde *Compañeros*, con confirmación).

**Hablar con los compañeros**

- **Chat de texto**: la **T** abre el chat (también sentado en un banco); Enter envía y Esc cancela.
- **Mensajes rápidos**: con el botón del mapa rápido pulsado, cada dirección manda un aviso: «¡Aquí!» marca tu sitio,
  «¡A por él!» marca el enemigo más cercano, «¡Ayuda!» y «¡Espera!».
- **Chinchetas compartidas**: con «Mapa compartido», las chinchetas de cada uno salen también en el mapa de los demás.
- **Equipo del compañero**: en *Compañeros* se ve la mejora de su aguijón, sus muescas y sus amuletos.
- **Pensamientos del aguijón onírico**: la frase que saca uno al golpear con el aguijón onírico la ven todos los de la
  sala.

**Mundos y modos**

- **Alma de Acero y Buscador de Dioses**: al crear un mundo se elige el modo. En Alma de Acero, si caen todos a la vez,
  el mundo se pierde.
- **Empezar un mundo desde una partida tuya**: *Nuevo mundo › Desde una partida* copia una de tus 4 partidas (la
  original no se toca).
- **Ponerse al nivel del host**: un invitado sentado en un banco puede igualar su avance al del host desde
  *Compañeros*, ver antes qué gana y deshacerlo después. El host puede prohibirlo con un ajuste.
- **Copias de seguridad del mundo**: cada vez que el host abre un mundo se guarda una copia (las 5 últimas, en
  `Copias` dentro de la carpeta del mundo).

**Lo que hace el compañero se ve como en el juego**

- Las plataformas de los sueños se encienden también bajo los compañeros (antes parecían flotar en el aire).
- El agua y el ácido salpican a su paso; las palomas salen volando, los escombros se empujan, las setas rebotan y los
  escarabajos naranja huyen de quien esté más cerca.
- Su Portal Onírico se ve donde lo puso, y el banco trampa de la Aldea Distante lo muestra atrapado.
- Más sonidos del compañero: salto, pasos, deslizarse por la pared, caída y aterrizaje fuerte.
- Los fantasmas que dan esencia son de cada jugador, y las abejas de la Colmena y los hermanos del Abismo respetan el
  amuleto de cada uno (Sangre de Colmena, Corazón del Vacío).

**Enemigos y jefes**

- **Los enemigos atacan a quien les pega**: antes se iban con el jugador más cercano aunque otro les estuviera pegando.
- **Los jefes ya no cambian de jugador a mitad de un ataque** (Hornet a veces lo hacía).
- **La segunda fase del Señor de las Almas de sueño** ya no se queda quieta e invulnerable con 3 o 4 jugadores.
- **Los hermanos de la sombra del Abismo** mueren en todos los PCs a la vez (en los demás seguían vivos con 1 de vida).
- **Si algo no coincide entre los PCs** (un dato del mundo, un objeto de una sala, un enemigo vivo solo en uno), el mod
  lo detecta solo y lo corrige con lo del host, con un aviso corto.

**Más cosas**

- **El mod en los 11 idiomas del juego**: francés, alemán, italiano, portugués, ruso, chino simplificado y tradicional,
  japonés y coreano, además de español e inglés. Cambia al cambiar el idioma del juego.
- **Resumen al acabar la partida**: tiempo, jefes vencidos, geo, caídas y muertes.
- **Presencia de Steam**: tus amigos ven que juegas en coop y en qué zona.
- **El mando vibra** cuando cae un compañero.
- Ajustes nuevos del host: **«Compañeros en el mapa sin brújula»** (no por defecto) y **«La pausa para el juego»** (sí
  por defecto; con No, pausar en combate ya no te deja a salvo).
- Si un jugador tiene lag, el `ModLog.txt` dice si es del mod o del PC. Guía de problemas frecuentes en el README.

## 0.36.2

- **Hechizos que quitaban muchísima vida a los jefes**: un hechizo lanzado por un jugador cuyo PC no era el que movía
  al jefe podía golpearlo varias veces seguidas y quitarle un trozo enorme de vida. Ahora cada hechizo quita lo mismo
  que jugando solo, lo lance quien lo lance.
- **Teletransporte en los Panteones**: tras vencer al Defensor Blanco o al Campeón Fallido en un Panteón (también al
  Pariente Perdido y al Tirano de Alma, y en el Salón de los Dioses), todos podían salir del Panteón a una sala del
  mundo (como la del Defensor del Estiércol dormido), y el Defensor Blanco no desaparecía. Ahora el Panteón sigue con
  el siguiente combate como debe.

## 0.36.1

- **Mundos coop que desaparecían tras un apagado de golpe**: si el PC se apagaba mientras guardaba (por un corte de luz,
  por ejemplo), el mundo podía dejar de salir en la lista aunque sus archivos siguieran ahí. Ahora vuelve a salir solo, y
  los mundos se guardan de forma que un apagado de golpe no los daña.
- **Registro más detallado de las desconexiones**: el `ModLog.txt` anota cuándo deja de llegar la conexión, cuándo
  vuelve y por qué se corta, para encontrar la causa de las desconexiones.

## 0.36.0

- **Príncipe Gris Zote atascado a mitad del combate**: tras unos golpes podía quedarse quieto en el aire y el combate no
  se podía terminar. Ahora sigue peleando, en su sueño y en Godhome.
- **Zotelings que no salían**: cuando Zote escupía, a veces no salía ningún Zoteling, o salía en otro sitio para uno de
  los jugadores. Ahora salen de su boca para todos.

## 0.35.2

- **Partidas recientes**: el menú Multijugador recuerda las últimas partidas por IP en las que entraste y, en *Unirse a
  un mundo*, un botón «Volver con…» te devuelve sin escribir la dirección ni el código (también con el mando). Cada mundo
  coop conserva su código: el host lo abre siempre con el mismo.
- **Pinchos del Coliseo que no bajaban**: a veces seguían arriba para un jugador (sobre todo con el juego en pausa, por
  ejemplo estando caído) y no podía seguir la prueba. Ahora suben y bajan igual para todos.
- **La prueba de Oro se puede repetir**: la segunda vez que se entraba en la arena, los Retorcedores de Almas que se
  escondían ya no volvían a salir y la oleada 22 no acababa nunca. Ahora salen en todos los intentos.
- **Volver a una prueba del Coliseo**: quien salía a mitad ya no podía volver andando (la puerta llevaba a la sala de
  descanso). Ahora, si un compañero está en la arena, la puerta de la entrada lleva a ella.
- **La reja de la arena en el PC del invitado**: tenía la arena del lado contrario, así que el invitado podía salir y no
  volver a entrar. Además, mientras alguien la cruzaba los enemigos también podían salir por ella. Ahora nadie sale, quien
  llega tarde entra y los enemigos se quedan dentro.
- **Gulkas del Sendero Verde**: tras el combate del Cargador Musgoso, a una Gulka le podía faltar la hoja para un
  jugador y quedarse su escupitajo en pantalla para el otro. Ahora la sala se ve igual para todos.

## 0.35.1

- **Caídos debajo del suelo**: al morir en pinchos o espinas (las zonas de plataformas de Nido Profundo, Sendero Verde y
  Pico de Cristal), el cuerpo a veces quedaba debajo del suelo, donde nadie podía revivirlo. Ahora queda donde el juego
  te hace reaparecer tras un peligro.
- **Frascos de larvas**: en algunas salas no se podían romper y salía «Esperando a… para empezar el combate». Ahora se
  rompen siempre.

## 0.35.0

- **Entrar juntos al Coliseo de los Tontos**: al aceptar una prueba, la reja de la entrada solo se abría para quien la
  aceptó y los demás tenían que usar «Ir con». Ahora se abre para todos los que están en la entrada, y también para
  quien llega después.
- **Quien llega tarde a una prueba del Coliseo puede entrar**: la reja de la arena ya cerrada se cruza hacia dentro, como
  las rejas de los jefes, y no hacia fuera.
- **Los enemigos no se salen de la arena**: los enemigos podían perseguir hasta la pared a un jugador que estaba fuera de
  la arena y quedarse ahí, donde nadie podía pegarles (en el Coliseo de Oro no se podía terminar). Ahora un enemigo no
  pasa a quien no lo ve.
- **El Guerrero de Almas ya no salta de un jugador a otro** en el Coliseo: las plataformas ya no cuentan como paredes
  entre él y los jugadores.
- **Galien**: su guadaña va siempre con quien mueve a Galien, así que sus ataques son iguales para todos.
- **Oleadas del Coliseo que no acababan**: los Retorcedores de Almas que perdían al jugador se escondían por encima de
  la arena y no volvían a salir, y la oleada esperaba para siempre (a veces «no salían enemigos»). Ahora vuelven a
  aparecer mientras dura la prueba.
- **Gulkas**: la hoja que las tapa ya no desaparece en el PC de un jugador al matarlas.
- **Fragmentitas flotando en el aire**: si lo movía el PC de un jugador lejano, allí seguía dormido aunque el otro
  estuviera peleando a su lado, y un golpe lo despegaba de su pared. Ahora despierta en cuanto cualquier jugador lo
  tiene en pantalla, y lo mismo vale para otros enemigos que despiertan al acercarse la cámara.
- **Mapa compartido o propio**: nuevo ajuste del host, «Mapa compartido» (sí por defecto). Con «No», cada jugador tiene su
  propio mapa y ve solo dónde estuvo él. Al volver a «Sí», los mapas de todos se juntan.
- **Sonido mientras se revive**: mantener Focus junto a un cuerpo no sonaba nada hasta el final. Ahora suena la carga de
  Focus, para quien revive y para el caído, y al terminar los dos oyen el estallido de curarse, más fuerte que antes
  (no se oía en un combate).
- **Volumen de revivir**: nuevo ajuste de cada jugador, de *Sin sonido* a *400 %* (200 % por defecto), en *Pausa ›
  Multijugador › Skin y sonido* y en el menú Multijugador. Se cambia también con el mando.
- **La cámara en las salas normales**: desde la 0.34.0, al entrar por el borde de una sala la cámara a veces no se
  quedaba fija como en el juego. Ahora solo se deja de fijar con un jugador fuera de una arena cerrada.
- **Sin error al cerrar el host** mientras el invitado guardaba.

## 0.34.0

- **Los revividos ya no se quedan atascados en el suelo**: un jugador revivido en un combate de jefe podía quedar metido
  en el suelo. Ahora el cuerpo y el revivido quedan siempre encima del suelo.
- **Sonido al ser revivido**: suena el sonido de curarse con Focus, con un destello blanco y vibración del mando.
- **Sin daño cuando un compañero mata tu sombra**: si tu sombra estaba en otra sala, al recuperarla te podía golpear.
- **La aguja de Hornet vuelve**: la aguja podía desaparecer en el aire en vez de volver a ella.
- **Los jefes no se quedan quietos contra una pared**: un jefe podía seguir atacando a un jugador que se quedó fuera de
  su arena y quedarse atascado contra la pared. Ahora pelea con los que están dentro.
- **La cámara fuera de la arena de un jefe**: quien se quedaba fuera al cerrarse la arena tenía la cámara fija en ella y
  no se veía. Ahora se sigue viendo y puede cruzar la reja para ayudar.
- **Mando en el menú multijugador**: todas las páginas se usan con el mando, y B o A sacan de un campo de texto. Nuevo
  botón «Pegar dirección y código» para unirse por IP sin teclado y, con Steam, aceptar sobre un campo abre el teclado en
  pantalla de Steam.

## 0.33.1

- **Esencia de los guerreros soñadores para todos**: al absorber el fantasma de un guerrero soñador (Xero, Gorb,
  Marmu...), solo recibía la esencia el jugador que había empezado el combate. Ahora la reciben todos, también quienes
  están en otra sala.
- **Los fantasmas de los guerreros, desde cualquier jugador**: escuchar al fantasma o darle con el aguijón onírico desde
  un jugador que no había empezado el encuentro dejaba su caballero sin poder moverse, y el combate no empezaba. Ahora
  cualquiera puede hacerlo.

## 0.33.0

- **Revivir en el Coliseo**: quien caía sobre una plataforma se quedaba flotando en el aire al retraerse la plataforma, y
  nadie podía llegar hasta él. Ahora el cuerpo baja al suelo o, si el suelo está lleno de pinchos, aparece junto a un
  jugador en pie. Lo mismo con cualquier otro suelo que desaparezca bajo un cuerpo.
- **Los enemigos de cristal se quedan en sus paredes**: los bichos de cristal que disparan rayos podían soltarse de su
  repisa y girar en el aire cerca de los jugadores, disparando en todas direcciones.
- **Los disparos de cristal ya no se quedan en el aire**: los disparos de los enemigos de cristal voladores se congelaban
  en el aire en la pantalla del otro jugador, y seguían haciendo daño hasta salir de la sala. Ahora vuelan y se clavan en
  la pared en todas las pantallas.
- **Disparos de enemigos cuando alguien pausa**: los disparos de los enemigos de quien abre el menú de pausa ya no se
  quedan congelados en la pantalla de los demás.
- **Hora en el ModLog**: cada línea del mod lleva ahora la hora, lo que ayuda a comparar los registros de dos jugadores.

## 0.32.1

- **Tus tajos con tu skin**: con una skin, los tajos y las artes del aguijón se veían como los del juego en tu pantalla,
  aunque los demás jugadores ya los veían con tu skin. Ahora también los ves con tu skin.

## 0.32.0

- **Los Señores Mantis ya no se saltan un ataque**: en la segunda fase, un Señor Mantis podía quedarse escondido y quieto
  un rato cuando el combate pasaba de un PC a otro, porque la orden de su siguiente ataque llegaba justo durante el
  cambio. Pasaba más jugando por internet. Ahora el PC que toma al señor guarda esa orden y la cumple.
- **Vida de los jefes 4×**: nuevo valor en la opción *Vida de los jefes*.

## 0.31.3

- **Jefes aturdidos menos seguido con varios jugadores**: los jefes que se aturden tras unos golpes (Hornet, Vasija
  Rota, Hermano Perdido, Maestro y Tirano de Almas, Defensor del Estiércol, Coleccionista, Caballero de la Colmena, Grimm,
  Príncipe Gris Zote, Sly, Sheo y el Hollow Knight) necesitan tantas veces más golpes como jugadores haya en la sala. Con
  dos, Hornet pide 20 golpes en vez de 10; como pegan el doble de rápido, se aturde más o menos tan a menudo como jugando
  solo. El daño y la vida no cambian.
- **El HUD de la skin también en las salas de jefe**: al entrar directo en la sala de un jefe, el HUD de la skin (como el
  frasco de Rick Knight) no se ponía en todo el combate y se veía el normal. Ahora se prepara mientras carga la sala.
- El README tiene un GIF de dos PCs peleando juntos contra Hornet y un enlace a Ko-fi para apoyar el proyecto.

## 0.31.2

- **Desinstalar devuelve el juego entero como estaba**: se quedaba el `TeamCherry.Localization.dll` de la Modding API en
  vez de volver el original del juego (pasaba con todas las versiones del instalador). Si ya desinstalaste una versión
  anterior y el juego sin mods da problemas: Steam › clic derecho en Hollow Knight › Propiedades › Archivos instalados ›
  Verificar integridad.
- Instrucciones en español neutro.

## 0.31.1

Arreglos de la conexión por Steam.

- **"Invitar a jugar" en la lista de amigos de Steam**: antes, fuera del juego solo salía "Invitar a ver"; ahora sale
  "Invitar a jugar" mientras hosteas, y tus amigos ven "Unirse a la partida". También con "Solo invitados": ahí, a quien
  pulse "Unirse" sin invitación no lo deja entrar. Lo seguro con "Solo invitados" es invitar desde *Pausa › Multijugador
  › Invitar amigos de Steam*.
- **Por qué no puedes entrar**: si no se puede entrar en una partida de Steam, se dice el motivo (solo con invitación,
  llena o ya cerrada) en vez de un error general.
- Cuando el host cierra la partida, el invitado sale también de su sala de Steam.

## 0.31.0

**Jugar por Steam, sin abrir puertos.**

- **Sala de Steam**: al hostear se abre una sala de Steam. Tus amigos ven *Unirse a la partida* en su lista de amigos
  de Steam, o tu partida en *Multijugador › Unirse a un mundo* con un botón para entrar, sin escribir dirección ni
  código.
- **Invitar**: *Pausa › Multijugador › Invitar amigos de Steam* abre el panel de Steam para invitar a quien quieras
  (también desde la lista de amigos de Steam). Al aceptar, el mod entra solo en la partida; si el juego estaba
  cerrado, Steam lo abre, y si el amigo está jugando su partida normal, entra al volver al menú principal.
- **Quién entra por Steam**: en *Multijugador*, *Partidas por Steam*: **Amigos** (cualquier amigo de Steam),
  **Solo invitados** (sala privada: solo entra quien recibe la invitación) o **Nadie** (solo por IP).
- **Steam e IP a la vez**: en la misma partida unos entran por Steam y otros por IP. Si no se puede abrir el puerto,
  la partida se abre igual por Steam. Quien no tenga Steam sigue entrando al host por IP.
- **Seguridad**: la conexión por Steam va cifrada con el código de la partida, como por IP (Steam solo lleva los
  paquetes), y solo se aceptan conexiones de amigos, de los de la sala o del host al que te unes.
- La reconexión automática también funciona por Steam, y el host comprueba la versión antes de dejar entrar.

## 0.30.0

Todos los combates de jefes con varios jugadores, y el Panteón de Hallownest hasta su final.

- **Final del Panteón de Hallownest**: cada jugador acaba la Radiancia en su PC. Todos dan los golpes finales con su
  propio botón de atacar y ven la cinemática del final al acabar el suyo; antes el primero en acabar se llevaba a los
  demás. Durante el final no se ven los caballeros ni los nombres de los compañeros.
- **Subida de la Radiancia**: el abismo sube para todos cuando sube cualquiera, y cada jugador reaparece en la última
  plataforma pasada en vez de caer al abismo una y otra vez. Sus rayos, la sombra que sube y las plataformas se ven en
  todos los PCs, sus orbes salen donde se cargan y ya no se queda quieta en el aire si cambia de PC a mitad de un
  teletransporte.
- **Recipiente Puro**: su nombre y su ataque de burbujas salen para todos, en los mismos sitios.
- **Panteones**: los compañeros que entran con el que empieza un Panteón ya no se quedan con la pantalla negra, y el
  que cae en un Panteón revive junto al grupo en la sala del siguiente jefe.
- **Personajes, de cada jugador**: cada uno oye cada conversación desde el principio (Zote ya no le pregunta al
  segundo por qué lo sigue molestando), y el personaje que se va tras hablar (Zote, Quirrel, Cloth, Tiso...) solo se
  va para el jugador que habló con él.
- **Barras de vida**: solo tiene barra el jefe que está peleando (los seis Caballeros Vigía mostraban seis). El Rey
  Vengamosca y la Madre Gruz cuentan como jefes: barra, vida extra y espera a todos.
- **Señores Mantis**: dos jugadores pueden desafiarlos a la vez. **Maestro de Almas**: el orbe falso desaparece para
  todos, todos caen al piso de abajo y su orbe sale donde se carga. **Hornet**: la Capa de Polilla cae en todos los
  PCs y el sueño de los Soñadores empieza en cuanto cada jugador la recoge.
- **Enemigos que solo tienen algunos PCs** (una parte de la sala que no se cargó en el PC del dueño de la sala): los
  mueve uno de esos jugadores en vez de quedarse quietos hasta que alguien los golpea. El **Menderbug** sale para
  todos si le sale a cualquiera.
- **Instalador**: ahora es un solo programa, sin PowerShell por debajo, y con un icono nuevo (una sombra). Es el
  mismo archivo en todas las versiones, así que Windows debería avisar menos al abrirlo con el tiempo. Una
  instalación hecha con el instalador anterior se actualiza y se desinstala igual.

## 0.29.0

La historia entera con varios jugadores, de los primeros jefes a los dos finales del Hollow Knight y la Radiancia,
además de la Compañía de Grimm, Grey Prince Zote, el Coliseo y un Panteón entero.

- **Panteones juntos**: cuando un jugador empieza un Panteón, los que están en el Atrio entran con él, con las mismas
  ataduras, y el grupo pasa junto a cada jefe (también al salir de la sala de descanso). Antes lo peleaba solo.
- **Hollow Knight**: ya no se queda quieto para siempre en la escena de Hornet. Todos ven la absorción del cuerpo y la
  apertura del Huevo Negro, la haga quien la haga. Cualquiera entra en la Radiancia con el aguijón onírico, y la
  entrada ya no se dispara sola.
- **Radiancia**: pasa de fase y recibe el golpe final de cualquier jugador, no solo del que la mueve en su PC.
- **Partes de sala que piden una habilidad** (el combate del Señor Traidor, la pared del Falso Caballero, la puerta
  del Abismo, el puente del Pico de Cristal...): se cargan si alguien del grupo la tiene, así la sala es igual para
  todos.
- **Maestro de Almas**: todos ven la secuencia del orbe falso y caen juntos al piso de abajo; su primera fase tiene
  barra de vida.
- **Guerreros soñadores**: empiezan para todos, y al salir de los **sueños** ya no se quedan compañeros de pie sin
  control.
- **Cloth** pelea contra el Señor Traidor en todos los PCs; Xero, Flukemarm y el cuerpo del Maestro de Almas ya no se
  traban en algunos PCs; un jefe dormido ya no cambia de PC una y otra vez.

## 0.28.0

Partidas de 3 y 4 jugadores.

- **Jefes**: un PC que solo miraba ya no retoma un jefe con un estado viejo (volvía a un ataque o fase anterior).
- **Ascensores, Coliseo y Señores Mantis**: cuando dos jugadores los usan a la vez, todos los PCs acaban de acuerdo
  en quién los mueve (antes se paraban para un tercero).
- **Presentaciones de jefe**: con dos a la vez, el caballero sigue quieto hasta que acaban las dos.
- **Personajes de misión**: si el cambio lo hace alguien en otra sala, el personaje se vuelve a comprobar.
- **Caídos**: un caído ya no se queda siguiendo a alguien que está en un sueño, una cinemática o Godhome.
- **Bancos**: cuatro en el mismo banco, sin meterse en la pared.
- **Revivir**: con dos reviviendo a la vez, el aviso ya no parpadea y quien termina segundo recupera el alma.
- **Mapa**: cada compañero con su color y su nombre.
- **Dificultad**: la vida extra de enemigos y jefes crece con cada compañero en la sala (1,5× con dos jugadores es 2×
  con tres y 2,5× con cuatro).
- **"Ir con"**: varios que van a la vez con el mismo compañero aparecen en sitios distintos.
- Un jugador nuevo ya no hereda lo que controlaba otro que se fue, y el host ya no pierde datos cuando reenvía mucho.

## 0.27.0

- **Los jefes ya no cortan su ataque al cambiar de jugador.** Cada jefe lo mueve el PC del jugador más cercano, y
  cuando el otro se acercaba el jefe cambiaba de PC a mitad de un ataque: lo empezaba otra vez hacia el otro
  caballero. Ahora espera a terminar el ataque y cambia entre uno y otro (como mucho 4 s después).

## 0.26.0

Revisión completa del mod: 172 fallos encontrados, todos arreglados o revisados, y 16 más que salieron al comprobarlos.

- **El compañero**: la oscuridad de las salas oscuras se abre a su alrededor; se ven su escudo de Carefree Melody, su
  Baldur Shell, la recarga del Shade Dash y sus muertes en pinchos, en ácido y de verdad.
- **Enemigos y jefes**: el daño que no es un aguijonazo (Flukenest, Spore Shroom, Defender's Crest) cuenta para
  todos; los jefes esperan a todos sin límite de tiempo; un jefe que cambia de PC sigue peleando; el Falso Caballero
  cuenta cada armadura rota como una fase; las invocaciones y disparos "con el tiempo" (Rey Vengamosca, Hornet en los
  Bordes del Reino, Nosk, Hollow Knight) salen en todos los PCs.
- **Mundo compartido**: el puente de la Ciudad de las Lágrimas, los tranvías, las máquinas de peaje, el ascensor del
  Palacio Blanco, las plataformas del Coliseo y de la Radiancia y los huevos del Cañón de Niebla, iguales para todos.
  Las estatuas de Dios Hogar, el alma máxima y el robo de Millibelle, de cada jugador.
- **Revivir y sesión**: un caído ya no lanza hechizos ni hace dash; un invitado que sale al menú sale de la partida; en
  un Panteón el personaje del invitado nunca se guarda sin amuletos; un encuentro con un jefe ya no se traba si quien
  lo lleva cae en el diálogo.
- **Interfaz e instalador**: el HUD del compañero se esconde con el inventario y cambia de idioma; los menús se usan
  con mando; el instalador soporta una actualización del juego en Steam y carpetas con `[ ]`.
- **Red y seguridad**: el código de la partida se estira con PBKDF2 y el host no responde a quien no lo conoce; los
  paquetes falsos ya no pueden agotar la memoria ni echar a un jugador.

## 0.25.0

Arreglos de la tercera partida entre dos PCs.

- **Garpedes** (Nido Profundo): van por el mismo sitio y a la vez para los dos.
- **Señores Mantis, segunda fase**: la guadaña ya no sale primero hacia fuera de la arena.
- **Oscuridad en Nido Profundo**: la vista de un jugador ya no se queda negra cuando su compañero se aleja.

## 0.24.1

Arreglos de la segunda partida entre dos PCs.

- **Señores Mantis**: al repetir el desafío sale siempre la primera mantis; el cartel ya no se apaga antes de tiempo;
  su estela ya no se queda congelada.
- **Bretta y otros personajes de misión** ya no desaparecen delante del compañero que está en la sala.
- **Ascensores** de Bocasucia y de la estación del ciervo: se mueven para los dos.
- **Los enemigos vuelven** al descansar en un banco y al morir, como en el juego normal.
- La música de la sombra se quita al matar la sombra del compañero, y el cuerpo de un caído lleva su skin.

## 0.24.0

- **Nuevo**: habilidades de cada jugador; viajar juntos en ciervo; bancos para dos; los invitados nuevos ven la
  cinemática del principio; el botín cae en el mismo sitio para todos; compañeros en el mapa solo con la Brújula
  Caprichosa; "en pausa" en el HUD; avisos de versión nueva en el juego; instalador `HKMultiplayer Setup.exe` con
  *Novedades*.
- **Arreglos de la primera partida entre dos PCs**: el Falso Caballero muere entero y abre las rejas; disparos del Elder
  Baldur, escupitajo del Gulka y vómito de los Ogros Hongo en el otro PC; sin ataques dobles al cambiar de PC; el Rey
  Vengamosca ya no se queda en el aire; efectos que se quedaban en pantalla; pasto, capullo de savia y campana del
  ciervo del Sendero Verde.

## 0.23.0

Arreglos de la primera partida entre dos PCs.

- Un error al procesar un mensaje ya no corta la conexión el resto de la partida.
- El Falso Caballero vuelve a salir tras *Recargar sala*.
- Tiktik y Reptantes ya no van a saltos; los Goam salen y se esconden a la vez para todos.
- El orbe de alma de una skin ya no parpadea.

## 0.22.1

- Instalador: el texto de los botones desactivados se lee (en blanco).

## 0.22.0

- **Compañeros en el mapa**, en rojo si están caídos (opción del host).
- **Reconexión automática** del invitado, hasta 12 intentos (*Esc* la cancela).
- **Cuerpos siempre alcanzables**: quien muere sobre un pozo, pinchos o ácido queda en el último suelo seguro.

## 0.21.2

- Las piedras de geo sueltan geo para todos.
- Skins más rápidas y guardadas en caché (hasta 256 MB).

## 0.21.1

- Primera versión pública.

## Antes de publicarse (0.2.0 a 0.21.0)

Versiones de desarrollo, sin release.

- **0.21.0**: el mod en español o en inglés según el juego, e instalador con ventana.
- **0.20.x**: misiones de NPC sin desincronizar ni avanzar dos veces; jefes que cambian de dueño, cabeza del Falso
  Caballero y barras de los sueños.
- **0.19.0**: ir con un compañero y ajustes del host.
- **0.18.x**: efectos de amuletos y acompañantes del compañero; Grimm, Tirano de Almas, Hollow Knight, Radiancia,
  Campeón Fallido, Falso Caballero y crías de la Colmena.
- **0.16.0 a 0.17.0**: progreso compartido y el Coliseo de Oro sin atascos.
- **0.15.x**: efectos del otro jugador; Coliseo de Plata entero.
- **0.14.x**: rompibles y guardables compartidos; el Coliseo ya no se atasca entre oleadas.
- **0.12.0 a 0.13.0**: diálogos de jefe compartidos y combates que esperan a todos.
- **0.9.0 a 0.11.0**: cofres, peligros animados al mismo ritmo y el Coleccionista con sus tarros.
- **0.7.0 a 0.8.0**: Señores Mantis, traspaso de enemigos entre PCs, entrar a mitad de un combate y el Coliseo.
- **0.4.0 a 0.6.x**: jefes iguales en los dos PCs (daño, arena, efectos) y el Guardián de Cristal con sus rayos.
- **0.3.0**: los enemigos atacan a los dos jugadores.
- **0.2.0**: golpes y sonidos de enemigos en todos los PCs.

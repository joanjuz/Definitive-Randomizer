# Diamante Brillante y Perla Reluciente (Switch)

Estado: **beta**. Comprobado con los archivos reales de los dos juegos y probado en Ryujinx con un mod randomizado de cada uno.

## Qué necesitas

- Una extracción del juego con la actualización **1.3.0**: una carpeta con `RomFS` y `ExeFS`. El programa no descifra juegos.
- Los archivos de datos deben ser los originales, sin mods. Otras versiones se rechazan.

| Juego | ID del título | Compilación |
|---|---|---|
| Diamante Brillante | `0100000011D90000` | `94CEAE325C205C4B9D6F7235552F28FD` |
| Perla Reluciente | `010018E011D92000` | `38F59CBDA2EB9C44B72F94C4D25935A2` |

## Uso

1. «Abrir proyecto…» y elige la carpeta (o arrástrala a la ventana).
2. Edita cada sección a mano o randomízala con vista previa, igual que en los juegos de DS. Los cambios se guardan solos y se pueden deshacer.
3. «Exportar mod…», en Inicio: elige dónde crear la carpeta, para Ryujinx o para una tarjeta SD con Atmosphère.
4. Copia el mod donde indica su `LEEME.txt` y empieza una partida nueva.

La carpeta lleva `cambios.txt` (todo lo que cambió) y `receta-bdsp.json`, que se carga en «Global Template y Batch» para repetir el mismo mod. La extracción nunca se modifica y una carpeta con contenido no se sobrescribe.

## Qué se puede hacer

- **Editar y randomizar** Pokémon, movimientos, Level Up, evoluciones, MT, compatibilidad de MT/MO, movimientos huevo, entrenadores, encuentros (con Poké Radar, miel, Jardín Trofeo, Gran Pantano y Subsuelo), combates fijos, regalos y huevos, iniciales, intercambios, objetos del suelo y ocultos, tiendas, objetos y precios, y Recogida.
- **Entrenadores:** además de lo de DS, naturaleza, IV y EV de cada Pokémon.
- **Ajustes:** captura fácil, eclosión rápida, sin EV al ganar, precios equilibrados, Caramelo Raro barato, intercambios que aceptan cualquier Pokémon, objetos persistentes, Repelente Infinito, Caramelo Infinito, topes de nivel por medalla, probabilidad de shiny, y recordar movimientos y cambiar el mote desde el menú del equipo, quitar la mecánica de afecto, y los quince ajustes sueltos que se explican abajo.
- **Perfiles** compartidos por los dos juegos, Global Template y Batch de 1 a 20 mods.
- **Perfiles oficiales** OF-01 a OF-08, con los niveles según la historia.
- **Crear un perfil desde un mod** ya hecho, con copia fiel o con la misma estructura.

Nunca se reparten los movimientos que el juego oculta ni objetos sin nombre.

## Límites

- El maletín dice el nombre y la categoría de los iniciales nuevos, pero sigue enseñando a Turtwig, Chimchar y Piplup. El parche que cambiaba el modelo está desactivado: con Aron, Cleffa y Chimchar el juego se cerraba al verlos.
- En los combates fijos, el modelo del mapa es el original. El combate y el grito son los del nuevo.
- Con «Intercambios: aceptar cualquier Pokémon», los cuatro personajes aceptan cualquiera que no sea un huevo; el diálogo sigue nombrando el suyo. El ajuste cambia la ventana, el guion y una comprobación del programa (`exefs`). **Copia siempre `exefs` junto a `romfs`:** sin él, el juego se detiene al entregar otra especie.
- Con «Objetos persistentes», los objetos equipados que se gastan, se lanzan o te quitan vuelven al terminar el combate. El juego ya devolvía los que no se gastan, solo contra entrenadores; el ajuste cambia esa rutina (`exefs`, 11 instrucciones medidas en cada juego). Contra un entrenador vuelve siempre lo que llevabas; contra un salvaje, solo si el Pokémon acaba sin objeto, para que conserves lo robado o cambiado. No afecta a la Torre Batalla ni a los combates en línea. Si capturas al salvaje que te robó el objeto, te quedas con los dos.
- **Objetos infinitos (Repelente, Caramelo y Cura):** son objetos clave. Van al bolsillo de objetos clave (`fld_pocket` 8), no se pueden vender ni equipar, y cada tienda vende uno solo: si ya lo tienes, la tienda responde que no te cabe. El límite está en el programa (`KeyItems`, 23 instrucciones). Con un mod anterior a este cambio siguen en su bolsillo de antes y el mod se lee igual; en una partida que ya los tenía cambian de bolsillo al poner el mod nuevo.
- **Repelente Infinito:** objeto clave nuevo, a la venta en todas las tiendas Pokémon por 10 ₽. Se enciende al usarlo y se apaga al volver a usarlo; no se gasta ni se puede vender o equipar. Si había otro repelente activo, lo sustituye. Los repelentes normales no cambian. Ocupa el hueco del «Bolsillo Mejoras» (objeto 125), que el juego no entrega, usa el icono del Repelente Máximo y nunca entra en los sorteos. Apágalo antes de quitar el mod: sin él, el efecto duraría 32 767 pasos.
- **Caramelo Infinito:** objeto clave nuevo, a la venta en todas las tiendas Pokémon por 10 ₽. Sube niveles como el Caramelo Raro y deja elegir cuántos de una vez, no se gasta, respeta los topes y no se puede vender ni equipar. Ocupa el hueco del «Tarro de Caramelos» (objeto 124), que el juego no entrega, y usa el icono del Caramelo Raro. Nunca entra en los sorteos de objetos.
- **Topes de nivel de tus Pokémon:** nueve números, uno hasta vencer a cada líder y el último hasta ganar la Liga; después no hay tope. En el tope no se gana experiencia, ni en combate ni al capturar. El Caramelo Raro no sube de nivel, pero sí sirve para evolucionar, como en el nivel 100. Un Pokémon capturado o recibido por encima del tope conserva su nivel.
- **Sin afecto en combate:** quita la experiencia extra, los críticos, esquivar, aguantar con 1 PS, las curaciones y los mensajes que da una amistad alta. La amistad no cambia: las evoluciones y los movimientos que dependen de ella siguen igual. Son 2 instrucciones, en la comprobación por la que pasan todos esos efectos.
- **Sin mochila contra entrenadores:** el menú del combate no la muestra, igual que en la Torre Batalla. Son 3 instrucciones en la función que prepara ese menú; salvajes, objetos equipados y objetos del rival no cambian.
- **Todos los Pokémon de las guaridas desde el principio:** cada especie de `UgEncount_NN` pasa al primer momento de la historia y recibe peso en los seis. El nivel sigue dependiendo de las medallas. No toca el programa.
- **Venta por medallas (`BadgeShop`):** cinco grupos (piedras básicas, piedras especiales, otros objetos evolutivos, mentas y las seis vitaminas), cada uno desde las medallas que elijas o sin vender. Son filas de `ShopTable` para todas las tiendas, la misma forma que usa el juego. Las mentas pasan de 20 a 3000 ₽ mientras se venden. Un perfil con cuatro números sigue valiendo: no vende vitaminas.
- **Compra única (`SinglePurchase`):** las tiendas especiales venden una unidad de cada producto. Tiene su propia sección más abajo.
- **Experiencia solo para quien combate:** el juego siempre reparte la mitad al resto del equipo; aquí se apaga. Los puntos de esfuerzo siguen a la experiencia.
- **Intercambio sorpresa:** los cuatro diálogos dejan de nombrar el Pokémon que dan, en los diez idiomas; se ajusta también el ancho guardado de cada línea. Solo datos.
- **Obediencia:** la función que decide si un Pokémon de otro entrenador puede desobedecer responde siempre que no (2 instrucciones).
- **MT infinitas:** al terminar de enseñar un movimiento, la mochila pierde 0 MT en lugar de 1.
- **Captura sin penalización:** el juego multiplica por 0,1 la captura de un Pokémon con más nivel que el tuyo; deja de hacerlo.
- **Shiny visibles en las guaridas:** el Subsuelo pedía siempre el modelo normal; ahora pide el del Pokémon que va a salir.
- **Miel al instante:** el árbol está listo desde el primer minuto. Si no acude ninguno, se puede untar otra vez.
- **Pokémon del Subsuelo con otro aspecto:** el modelo que se ve en la guarida es de otra especie, del mismo medio (tierra o agua) y de tamaño parecido; el combate usa el Pokémon que tocó. El aspecto sale del valor propio de cada Pokémon, así que no cambia al volver de un combate. Los shiny se muestran tal como son.
- **Combates al doble de velocidad:** mientras dura el combate, el tiempo del juego va al doble y vuelve a lo normal al terminar. Al pulsar la palanca derecha en un combate se quita o se pone; la elección se guarda en la partida (marca de sistema 990, que el juego no usa). El sonido no se acelera.
- **Objetos robados a la bolsa:** solo contra salvajes y solo si tu Pokémon empezó sin objeto.
- **Tipo real de Poder Oculto:** en los botones del combate, en los datos y en las Cajas.
- **Valoración de estadísticas:** el botón + de las Cajas no espera a la marca que da la Torre Batalla.
- **Poké Radar:** la cadena gana todos los sorteos al vencer o capturar, y se carga con un paso.
- **Mapa sin desenfoque:** la distancia a la que el fondo se vuelve borroso pasa a ser enorme.
- **Legendarios que reaparecen, superentrenamiento a cualquier nivel y bicicleta en el Subsuelo:** no tocan el programa. Los dos primeros cambian los guiones; el tercero, la tabla de zonas (508–617). Los del Parque Hansa siguen gastando una losa por intento.
- **Pokémon de evento y de cierto día (`OpenEvents`, `AnyDay`):** solo guiones. La pregunta se sustituye por su respuesta en la misma variable (`LOAD`), sin tocar las demás condiciones.
  - `OpenEvents`: `SaveRendouEnable` (1027) en `t03`, `t01r0202` y `d05r0116`; el objeto 454 y el trabajo 275 en `c02`, `c02r0401` y `d30r0101` (Darkrai); el objeto 452 y el trabajo 276 en `r224` y `d18` (Shaymin).
  - `AnyDay`: el día de la semana (658) en `d02` (Drifloon) y la franja horaria (554) en `d25r0106` (Rotom). Las marcas 1123 y 1131 se borran cada día, así que hay un combate diario.
  - **Sin probar en el juego.**
- **Probabilidad de shiny:** se repite la tirada del juego (2 a 128 veces desde la ventana). Afecta a salvajes, Subsuelo, regalos, huevos y entrenadores. Los intercambios de la historia nunca son shiny.
- **Menú del equipo:** «Recordar movimiento» solo aparece si hay algo que recordar; es gratis. «Cambiar mote» usa el teclado del Evaluador de Motes; vacío, recupera el nombre de la especie. No aparecen en los huevos ni en las cajas.
- Estos ajustes necesitan `exefs`. Falta probarlos dentro del juego.
- «Movimientos por nivel» puede alargar las listas (hasta 31 filas), como en los juegos de 3DS. «Comenzar con 4 movimientos» completa las 13 especies que tienen menos, como Abra.
- «Escalado según la cronología de la historia» usa el orden de estos juegos (guía de Bulbapedia y mapas del juego), no el de Diamante y Perla. El postgame conserva sus niveles.
- Al cambiar la especie pedida o la entregada, el diálogo dice los nombres nuevos en los diez idiomas. Los adjetivos del texto original no cambian («Pokémon Pez Ala»).
- Mesprit y Cresselia, que huyen por la región, se cambian con un parche pequeño (`exefs`) que va en el mismo mod. Deben ser dos especies distintas. Si ya los despertaste en una partida, empieza otra.
- No hay tutores, tabla de tipos ni texto rápido: dependen del programa del juego o no existen aquí. Por eso no están OF-09 ni OF-10.

## Excavación del Subsuelo

En «Mecánicas», «Excavación del Subsuelo», se elige qué objetos pueden salir al excavar: uno a uno, «Gemas y todas las piedras evolutivas» o «Solo piedras evolutivas, todas». Es un cambio de datos y no necesita la carpeta `exefs`.

- **Sorteo del juego:** cada pared esconde de dos a cuatro tesoros. Uno puede ser una caja con estatua (50 %; siempre durante la bonificación de los Diglett), que esta opción no cambia. Los demás salen por peso de `DepositItemRawData` (`DigFossil/dig/digfossilcontroller`), con una columna por juego y momento: al principio, más adelante y con la Pokédex Nacional. El peso se reparte entre las copias giradas del objeto y se pierde el resto de la división.
- **Objeto quitado:** peso cero en las seis columnas. El juego ya lo hace así con la Piedra Oval, que no sale nunca.
- **Piedras que el juego no entierra:** Oval, Día, Noche, Alba y Hielo, sin marcar por defecto. Pesan 3 al principio y 15 después, como las demás piedras. La Oval ya tiene fila, nombre e imagen y solo le falta peso. Las otras cuatro ocupan los números libres 62–65 de `UgItemTable`, con una fila nueva y su nombre en los diez idiomas. El juego no trae su imagen: se ven como la Solar, la Lunar, la Agua y la Roca Helada, con un nombre nuevo en los dos atlas (`dig_texture_atlas` y `dig_result_items_atlas`).
- **Objetos para evolucionar:** Escama Bella, Escama Dragón, Electrizador y Magmatizador, con la misma técnica y el mismo peso, en los números 66–69. Se ven como la Escama Corazón, la Piedra Dura, la Bola Férrea y la Roca Calor. Sin marcar por defecto y fuera de las selecciones de piedras.
- **Protección:** el juego repite el sorteo hasta que el objeto cabe, y solo admite una tabla por pared. Si no quedara ningún objeto pequeño (3×3 como mucho), repetible y con peso durante toda la partida, se quedaría en un bucle; esa selección se rechaza. Con tres objetos ya colocados siempre queda un hueco de 3×3 (comprobado con todas las posiciones).
- **Perfil:** `DiggingBans`, con los números de `UgItemTable` separados por comas. Cada aplicación sustituye a la anterior y `0` los devuelve todos. `DiggingAdds` hace lo mismo con las piedras añadidas (23 y 62–69); las dos opciones son independientes.
- **Sin probar en el juego.**

## Mecánicas de la aplicación

«Mecánicas» (SISTEMAS) tiene una tarjeta por mecánica y cada una abre su subpágina, como en los juegos de 3DS. Aplicar una es una operación más del historial; lo que ya está aplicado sale marcado y se quita deshaciendo la operación.

- **Desgaste de la pared al excavar:** «La pared aguanta el doble» reduce a la mitad el desgaste de cada golpe (martillo 8 → 4, pico 4 → 2); con «nunca se derrumba» no hay desgaste.
- **Experiencia (`ExperiencePercent`, 10–1000):** el juego divide por 5 con una multiplicación y un desplazamiento; el parche cambia esas tres instrucciones. También afecta a la experiencia por capturar. Los topes se respetan.
- **Cura Infinita (`EndlessCure`):** objeto clave nuevo en el hueco 123, con el icono de la Ceniza Sagrada, a la venta por 10 ₽. Cura PS, PP y estados de todo el equipo fuera de combate, también en el Subsuelo.
- **Centro Pokémon sin esperas:** cambia el guion común (`common_scr`), sin tocar el programa. Conserva el aviso del Pokérus y la despedida; el despertar tras una derrota no cambia.
- **Texto instantáneo (`InstantText`):** solo con la velocidad «rápida» de las opciones del juego.

## Compra única

- **Dónde:** el segundo mostrador de las tiendas Pokémon (`FS` con zona), las tiendas especiales (`FixedShop`) y la Torre Batalla (`BPShop`). El mostrador principal, las pegatinas y el Subsuelo no cambian; lo que vende el mostrador principal tampoco se limita en el segundo.
- **Qué recuerda:** cada producto tiene una marca de la partida según su hueco en la tienda, de la 2000 a la 2511. El juego reserva 4000 y usa hasta la 1756. La marca se pone después de pagar: cancelar o no tener dinero no cuenta.
- **Aviso:** «Ya compraste este objeto.», en los diez idiomas. Es la fila 26 de `ShopMessage` y la etiqueta `SS_fld_shop_900`.
- **Objetos sin límite (`UnlimitedItems`):** los que marques se compran las veces que quieras. La lista va en el parche, así que se recupera al analizar un mod.
- **Límite conocido:** si cambias lo que venden esas tiendas con la partida empezada, un hueco ya comprado sigue marcado aunque ahora venda otra cosa.
- **Programa:** tres llamadas cambiadas en `ShopBuy` y código propio con la tabla de productos, que se rellena al exportar.

## Objetos, precios y Recogida

- **Objetos y precios (`Items`):** precio en dinero y en Puntos de Batalla y, según el objeto, PS y PP que recupera, estados que cura, puntos de esfuerzo, amistad, niveles que sube en combate, fuerza del efecto al llevarlo (un porcentaje, unos PS o unos turnos), potencia con Lanzamiento y pasos de los repelentes. Cada objeto enseña solo lo que ya hacía. Son columnas de `ItemTable` que el juego lee también en combate.
- **Precios al azar:** entre dos porcentajes del precio actual, de 10 en 10; los Puntos de Batalla, solo si se pide. Un objeto a la venta no puede costar 0.
- **Recogida (`Pickup`):** los 29 objetos y su probabilidad en cada tramo de diez niveles (`MonohiroiTable`). Cada tramo debe sumar 100. Al randomizar cambian los objetos, no las probabilidades.
- Todo entra en el historial, los perfiles, Global Template, Batch y el análisis de un mod. No toca el programa.

- **Nombres en las listas:** cada objeto del mapa dice en qué lugar está. Sale de los mapas del juego: el objeto lleva la etiqueta del guion que lo entrega. Nueve de 540 no están en ningún mapa. Las tiendas especiales dicen el lugar o lo que venden.

## Combates dobles y varios equipos

- **Marcas:** dos columnas de `TrainerData` que valen 0 en los 707 entrenadores y que el juego no lee. En `HpRecoverFlag`, el primer bit es «combate doble» y el resto cuenta los equipos extra; `GiftItem` guarda la primera fila extra de `TrainerPoke`. Sin el parche (`exefs`) las marcas no hacen nada.
- **Dobles:** solo combates contra un entrenador, y cada equipo necesita dos Pokémon. Si el jugador tiene un único Pokémon en condiciones, o va con un acompañante, el combate es individual.
- **Quién combate en doble (`DoubleFor`):** además del porcentaje, se elige entre todos, solo líderes, Alto Mando y Campeona, también rivales y jefes, o solo entrenadores normales. El porcentaje se sortea entre los elegidos. También en DS.
- **Varios equipos (`TeamVariants`, 2–4):** líderes, Alto Mando, Campeona, rivales y jefes del Equipo Galaxia. El juego elige uno al azar en cada combate, también al repetirlo tras perder. Comparten nombre, objetos e inteligencia. Las filas extra van siempre en el orden de sus entrenadores, para que un perfil dé los mismos números.
- **Estilos (`TeamStyles`):** el 2.º equipo prefiere ataque y velocidad, el 3.º vida y defensas, y el 4.º lluvia: lo abre un Pokémon con Danza Lluvia y Roca Lluvia, que los conserva aunque después cambies movimientos u objetos. Es una preferencia: respeta el tipo del líder, la fuerza pedida y no repetir especies. El primer equipo no cambia.
- **Etapas:** «No usar evoluciones antes de su nivel» cambia una especie por la anterior si su nivel no llega; las evoluciones sin nivel cuentan como 25 (la primera) y 36 (la segunda), y las que salen de una cría, como 1. «Forzar la fase intermedia» y «Forzar evolución final» mandan sobre esa regla desde su nivel. También en los juegos de DS.
- **Salvajes por mapa o por lugar (`WildArea`):** la misma especie original tiene siempre el mismo reemplazo en todo el mapa, o en todos los mapas con el mismo nombre (solo aquí). «Al repartir por mapa, separar tierra, surf y pesca» da un reemplazo a cada medio.
- **Sin probar en el juego:** el código nuevo está comprobado con emulación en las dos versiones.

## Datos técnicos

- Los archivos de datos de la 1.3.0 son idénticos en los dos juegos; cada uno lee su tabla de encuentros (`FieldEncountTable_d` o `_p`).
- `pk3DS.Core/BDSP` lee y escribe los contenedores UnityFS y las tablas con su descripción de tipos. Solo se vuelven a escribir los archivos con cambios.
- El guion de la Columna Lanza (`d05r0116`) está dos veces en el archivo: se cambian las dos copias.
- El juego sigue recordando el inicial elegido por su número original (387, 390 o 393). El guion entrega la especie nueva a partir de él, así que el resto de la historia no cambia.

- **Imagen de los iniciales (desactivada, `BdspStarterView.Written`; un mod antiguo que la tenga se sigue leyendo):** `Demo_Gosanke` carga tres modelos con la especie escrita en el código y guarda la elección como posición. El parche cambia 39 palabras: las tres especies, la lista de gritos y el final del método que muestra el modelo, reescrito para aplicar además la escala de menú (`PokemonInfo.StatusScale`). La cámara es fija y los modelos tienen tamaño real; sin esa escala, los grandes saldrían cortados.
- **Niveles según la historia:** la cronología lleva `keepLevels`. Mientras el tope de un jefe no sea menor que su nivel original, ningún entrenador de su tramo baja del suyo.
- **Guaridas del Subsuelo:** el juego sortea con un peso por especie y momento de la historia, y 287 especies no tienen ninguno. Las que llegan nuevas a una guarida reciben el peso de su momento; sin él salía siempre la última candidata.
- **Lo que el juego guarda dos veces** cambia junto: tipos en el Subsuelo, formas con los mismos datos, descripciones de las MT, compatibilidad y copias por idioma de los intercambios, con la especie que piden el guion y la ventana.
- **Errantes:** la especie de los dos está en 18 instrucciones de cada juego, medidas por separado. La historia avanza con banderas y no la mira, y tras un combate solo se actualiza el registro si fue contra uno de los dos. El parche es IPS32 y solo se aplica a la compilación indicada arriba.
- **Código propio** (`BDSP/Code.json`): el Repelente Infinito, los topes, el menú y el Caramelo Infinito necesitan instrucciones nuevas (62, 104, 257 y 4, más 16 para elegir cuántos niveles sube el caramelo; los mods hechos sin estas últimas se siguen leyendo). Van en una tabla de depuración que el juego no ejecuta. La fuente, comentada, es `tools/bdsp-code/build.py`, con cada dirección medida por separado en los dos juegos. Los shiny solo cambian 4 instrucciones. Los nombres de las dos opciones se añaden al final de `ss_pokelist` y de la tabla `ContextMenu`.
- **Cronología** (`Story/BDSP.json`): la de Diamante y Perla, pasada a los entrenadores de estos juegos por nombre, clase y equipo.
- Un solo motor: `BdspSession` y los juegos de DS comparten `NdsSession`, los editores, los perfiles, Batch y el análisis.

## Comprobaciones

- `--bdsp-only` y `--bdsp-ui-only`: sintéticas, en el CI.
- `--bdsp-probe <extracción> <carpeta> <parte>`: con la extracción real, en partes que se pueden lanzar a la vez. `cells`, edición de cada campo, deshacer, maletín y errantes; `extras`, Repelente Infinito, Caramelo Infinito, topes, shiny, menú y experiencia; `teams`, combates dobles, varios equipos y salvajes por mapa o lugar; `options`, cada opción por separado; `mod`, todo junto, exportado y releído; `profiles`, plan y Batch; `analysis`, perfil desde un mod.
- La parte `items` comprueba la compra única, los objetos, los precios y Recogida: valores originales, edición, mod exportado y vuelto a leer, receta y análisis.
- `--bdsp-ui-probe`: la ventana real, sección por sección.
- `--nds-official-real <extracción> <carpeta> [OF-xx,…]`: los perfiles oficiales.
- Los mods generados también se abrieron con un lector independiente.

## Lista de pruebas en el juego

1. El juego arranca y permite crear una partida.
2. El maletín dice el nombre de cada inicial nuevo y lo entrega, y el rival usa el suyo en el primer combate.
3. Salvajes en la Ruta 202, pesca, miel y una guarida del Subsuelo.
4. Primer gimnasio: el líder conserva su tipo y sus Pokémon atacan.
5. Un objeto del suelo, uno oculto, una MT (nombre y descripción) y una tienda.
6. Un combate fijo (Drifloon o un legendario): combate, captura y que no reaparezca.
7. Un regalo o huevo, y un intercambio.
8. Una evolución que antes necesitaba intercambio.
9. Mesprit en el Lago Veraz: se le oye el grito del Pokémon nuevo, y al encontrarlo después por la región es esa especie, se puede capturar y no vuelve a salir.
10. Repelente Infinito: encenderlo, andar más de 250 pasos, apagarlo y ver que no se gasta. Con uno normal activo, encender el infinito; con el infinito activo, el normal se rechaza.
11. Tope: ganar combates al llegar a él, usar un Caramelo Raro y uno Infinito (se compra una sola vez en la tienda, va a los objetos clave y no se gasta), y repetirlo tras la medalla siguiente.
12. Menú del equipo: recordar un movimiento con hueco y con cuatro movimientos, cancelar en cada pantalla, y cambiar y vaciar el mote.
13. Compra única: comprar un objeto en una tienda especial, pedirlo otra vez (debe salir el aviso), cancelar otro y comprarlo después, guardar, reiniciar y comprobar que lo recuerda. Repetirlo en la Torre Batalla y con un objeto sin límite.
14. Objetos y precios: una Poción con otro precio y otra cantidad de PS, fuera y dentro de un combate. Recogida con un objeto cambiado.

# Espada/Escudo — randomización de tipos y habilidades

21 de octubre de 2026 · rama feature/switch-swsh-prototype · soporte experimental.

## Uso implementado

Desde Inicio, abrir Espada/Escudo · prototipo Switch, cargar la extracción preparada y desplegar Randomizar Pokémon. Elegir tipos, habilidades o ambos, una semilla entera de 0 a 4294967295 y el alcance (todas las entradas presentes o solo la seleccionada). Previsualizar no modifica el borrador ni la extracción. Añadir al mod, fijado en el pie de la ventana junto a la exportación, confirma los valores; Descartar cambios restablece la sesión. Si no se marca ninguna opción, no se randomiza nada y los cambios anteriores siguen siendo exportables.

Opciones: incluir formas alternas, conservar si cada entrada tiene uno o dos tipos, habilidades normales distintas y permitir Superguarda. La habilidad oculta se elige también, pero puede coincidir con una normal. Sin conservar el número de tipos, la selección entre monotipo y doble tipo tiene probabilidad 50/50. Las formas incluidas se randomizan independientemente. Todavía no hay herencia por evolución.

El editor manual incluye ahora los tres slots de habilidad como IDs Gen8. Sus campos son valores ushort, no bytes; se validan los límites 1–267 y se conservan los demás bytes de la entrada. La randomización utiliza solamente IDs observados en entradas presentes y resueltas de la tabla original, no una lista de habilidades de otra generación ni el pool modificado por una previsualización anterior.

Se preservan las especies que en la tabla original tienen habilidades ligadas a cambios de forma. La protección se extiende a todas sus formas, incluyendo tipos y habilidades. Los IDs protegidos también quedan fuera del pool. Es una política conservadora, no una certificación de que todos los casos especiales de combate estén cubiertos. La edición manual sigue siendo una operación explícita del usuario.

Protección actual por IDs: 59, 121, 122, 161, 176, 197, 208, 209, 210, 211, 225, 241, 248, 258, 266 y 267. Superguarda (25) se excluye salvo habilitación explícita. Si no hay suficientes candidatos para cumplir habilidades normales distintas, la previsualización se rechaza antes de aplicar nada.

## Reproducción e integridad

El algoritmo se identifica como swsh-personal-splitmix64-v1. Se usa un generador propio definido por aritmética de 64 bits y reducción sin sesgo, con streams separados por entrada y por tipo de operación. Activar habilidades no altera el sorteo de tipos con la misma semilla, alcance y entrada. No se modifica System.Random global ni los motores de 3DS.

Para reproducir un resultado se necesitan la misma tabla/borrador de entrada, tabla base del pool, semilla, opciones y versión del algoritmo. El manifiesto registra opciones, cambios por campo, operaciones, semilla, algoritmo, SHA-256 del borrador de entrada y resultado, hashes del proyecto y especies protegidas. La comparación neta cuenta cambios de valor; un ushort puede implicar dos bytes distintos. No se promete importar todavía el manifiesto como Global Template.

Cada propuesta pertenece a una sesión y hash concreto del borrador. Cambiar el borrador, origen, semilla, alcance u opciones invalida la propuesta antes de aplicarla. La aplicación realiza una confirmación única del conjunto de cambios. Un resultado sin diferencias netas no genera un mod nuevo. Los originales, entradas ausentes, formas no resueltas, campos no seleccionados y datos opacos permanecen sin cambios.

Exportación:

- Atmosphère · SD: atmosphere/contents/<TitleID>/romfs y manifiesto externo.
- Ryujinx · carpeta de mod: romfs directamente dentro de la carpeta nueva del mod, junto al manifiesto y LEEME. Copiar esa carpeta a la carpeta de mods del título y activarla en el emulador.

No sobrescribe destinos existentes ni escribe en la extracción. Las salidas nuevas se validan y publican desde staging.

## Archivos modificados en este hito

- pk3DS.Core/NX/SwordShieldPersonalTable.cs: doce campos, offsets y validación de habilidades ushort.
- pk3DS.Core/NX/SwordShieldPersonalRandomizer.cs: opciones, pool, protección y algoritmo puro con semilla.
- 3DS.Progressive.App/Services/Switch/SwordShieldProject.cs: propuesta en bloque, historial, reproducción y dos perfiles de exportación.
- 3DS.Progressive.App/SwordShieldPrototypeWindow.cs y .Randomization.cs: opciones, semilla, alcance, propuesta, aplicación y selección del formato de mod.
- 3DS.Progressive.Tests/SwordShieldChecks.cs: fixtures de habilidades válidas y extensión del enum de campos.
- 3DS.Progressive.Tests/SwordShieldRandomizationChecks.cs y Program.cs: pruebas de núcleo, servicio, interfaz y exportación con datos reales. Las suites swsh-only/swsh-ui-only ya están incluidas en el workflow pendiente de la rama.

## Validación de este hito

Compilación Release final con --no-incremental: 0 errores, 78 advertencias en archivos anteriores; no quedan advertencias en los archivos nuevos de Switch.

- --swsh-only: 143 aprobadas. Incluye Swsh_Rand_V1GoldenSeed123, Swsh_Rand_SameSeedReproducesWithoutSourceWrites, Swsh_Rand_OnlyEnabledFieldBytesChange, Swsh_Rand_ProtectsMechanicSpeciesAndAllForms, Swsh_Rand_ProjectJournalStoresSeedOptionsAndHashes, Swsh_Rand_ExportCarriesReproductionMetadata y Swsh_Rand_RyujinxLayoutContainsDirectRomfs.
- --swsh-ui-only: 20 aprobadas fuera de pantalla. Incluye Swsh_Rand_UI_BulkPreviewWaitsForApply, Swsh_Rand_UI_ApplyRecordsSeedAndEnablesExport, Swsh_Rand_UI_NoOptionsDoesNotBlockExistingModExport y Swsh_Rand_UI_ExportLayoutSelectorIsAccessible. No es prueba interactiva ni de DPI real.
- Regresiones específicas: interfaz visual95, guía233, compras únicas6 e iconos17 aprobadas.
- --synthetic-only: 3905 regresiones aprobadas, incluyendo las 143 del backend Switch; el resto ejercita los módulos y familias existentes.

Con la extracción de Espada facilitada por el usuario y la semilla 20261021 se generó un mod Ryujinx aislado: 740 entradas elegibles, 11 especies protegidas, 230 habilidades candidatas, 3620 valores modificados y 3730 bytes distintos. Se verificaron repetición determinista, offsets permitidos, slots normales distintos, pool, número de tipos y origen idéntico. SHA-256 del recurso final: F6F862DC6D748BDEA85BED4B9148B5B67D7F72BD561012C50C0E1B2471A60EED.

Salida de integración: C:/Users/usuario/AppData/Local/Temp/DR-SWSH-randomization-20261021/Espada-20261021-Ryujinx. Se preparó primero en esa carpeta de integración y después se copió una carpeta nueva a la ubicación de Ryujinx solicitada previamente por el usuario: C:/Users/usuario/AppData/Roaming/Ryujinx/mods/contents/0100abf008968000/DR-Prueba-Tipos-Habilidades-20261021. Se verificó de nuevo el SHA-256 instalado. Los mods anteriores no se sustituyeron ni se cambiaron sus estados de activación.

## Pendiente de prueba dentro del juego

La carga del mod que cambiaba el tipo de los iniciales ya fue confirmada por el usuario. Eso no certifica esta randomización nueva, las habilidades ni estabilidad durante combates/eventos. Escudo sigue sin prueba con extracción real.

Para validar habilidades, usar capturas nuevas y comprobar ficha y efecto en combate. Los Pokémon existentes guardan su propio ID de habilidad en la partida, así que modificar personal_total.bin no prueba que ese Pokémon de la partida vaya a actualizarse. No se modifican los guardados. La referencia del formato es G8PKM.Ability de PKHeX.

Para probar el nuevo mod, detener el juego, dejar activo únicamente un mod que reemplace personal_total.bin y reiniciar. Desactivar tanto Divine Sword como el diagnóstico de iniciales si se activa este randomizado. No se han modificado sus estados de activación. Comprobar equipo, movimientos, combate, cambio de forma y varios eventos. La reversión se hace desactivando el mod y reiniciando.

## Fuentes técnicas

- [pkNX PersonalInfo8SWSH](https://github.com/kwsch/pkNX/blob/master/pkNX.Structures/Personal/Info/PersonalInfo8SWSH.cs): estructura y offsets de datos personales.
- [pkNX PersonalRandomizer](https://github.com/kwsch/pkNX/blob/master/pkNX.Randomization/Randomizers/Personal/PersonalRandomizer.cs): referencia del alcance de herramientas existentes; no se importó su estado global ni su implementación.
- [PKHeX Ability](https://github.com/kwsch/PKHeX/blob/master/PKHeX.Core/Game/Enums/Ability.cs): correspondencia de IDs.
- [PKHeX G8PKM](https://github.com/kwsch/PKHeX/blob/master/PKHeX.Core/PKM/Shared/G8PKM.cs): almacenamiento de habilidad en el Pokémon de la partida.

Skills aplicadas: pk3ds-progressive-safety, wpf, dotnet-test/code-testing, dotnet-test/run-tests y dotnet-msbuild/binlog-generation. No existe un agente especializado test-engineer invocable en esta sesión; las pruebas se desarrollaron con el runner propio y registros de trabajo fuera del repositorio.

## Cierre de validación de esta iteración

Después de completar el núcleo y el servicio se ejecutó la suite sintética completa con 3905 comprobaciones aprobadas. El ajuste final de UI fijó «Añadir al mod» en el pie y desplazó el panel a la vista previa después de prepararla; se recompiló Release sin incremento y se repitieron las 20 comprobaciones de la ventana. Las 95 regresiones visuales pasaron también con la acción fijada. El último cambio fue esperar la operación del Dispatcher para no introducir advertencias CS4014; no modificó algoritmos ni formatos.

No se ejecutó interacción real de escritorio, escalado real de DPI, prueba jugable de esta randomización ni datos reales de Escudo. No se modificaron los motores 3DS, las extracciones, guardados o mods anteriores. Se añadió únicamente la carpeta nueva del mod de prueba autorizada por la instrucción previa de ubicación. No se hicieron commits ni push de este hito; el último commit de iconos sigue separado.

## Confirmación jugable del usuario — 21 de octubre de 2026

El usuario confirmó «Perfecto si funcionó» después de probar DR-Prueba-Tipos-Habilidades-20261021, la randomización de tipos y habilidades con semilla 20261021 en Espada mediante Ryujinx. Se registra como prueba jugable aprobada por el usuario para ese mod y entorno. Esta confirmación actualiza el estado pendiente de prueba jugable de los apartados anteriores; no procede de una sesión interactiva operada por el agente.

No se especificaron las especies, habilidades, efectos de combate ni duración exacta del recorrido probado. Por tanto, no acredita una cobertura exhaustiva de cada habilidad, forma o evento. Escudo, DPI/teclado real y los módulos futuros conservan sus verificaciones pendientes. No se modificaron código, ROMs, guardados o mods al registrar esta confirmación.

## Ampliación posterior: prioridades y estadísticas

Se añadió «Barajar estadísticas (preservar BST)» (antes «Mezclar estadísticas (conservar BST)»): permuta los seis valores de cada entrada elegible mediante un flujo de semilla independiente (dominio `0x53544154`). Si PS es 1 se conserva ese valor. Las protecciones de especies con mecánicas de forma también se mantienen. No genera nuevos BST ni herencia por evolución. El algoritmo anterior para tipos/habilidades conserva sus resultados cuando la opción nueva está desmarcada. La lista muestra nombres del banco de español (inglés si no existe) y BST.

Entrenadores, encuentros y Field Items tienen su propio panel, comparten el borrador y la exportación con datos personales. Ver [SWITCH_SWSH_PRIORIDADES.md](SWITCH_SWSH_PRIORIDADES.md). Una operación es reproducible con la misma semilla, opciones **y borrador de entrada**; aplicar otra operación sobre un borrador ya cambiado puede producir otro resultado. El manifiesto registra hashes de entrada/salida y el historial, pero todavía no existe replay de Global Template para Switch.

## Opciones de 3DS en «Randomizar Pokémon»

El diálogo sigue el orden y las etiquetas de las herramientas de lote de 3DS: «Variar estadísticas base» con su variación (%) y las casillas PS, Ataque, Defensa, Velocidad, At. esp. y Def. esp.; «Probabilidad de un solo tipo (%)» cuando no se marca «Conservar uno o dos tipos»; «Permitir Wonder Guard», «Excluir Shadow Tag y Arena Trap» y «Probabilidad de repetir grupo huevo (%)». Las opciones nuevas son propiedades versionadas: las recetas anteriores repiten los mismos sorteos.

## Formas alternativas y Pokémon que se pueden conseguir

- **Entrenadores:** como en el randomizador de 3DS, cada especie nueva recibe una forma sorteada. «Formas de combate y fusiones aleatorias» (desactivada por defecto) admite Kyurem, Necrozma y Calyrex fusionados.
- **Salvajes:** «Permitir formas de combate y fusiones durante la randomización» (0) y «Permitir formas regionales (Alola y Galar)» (1), las mismas opciones que en 3DS. La forma solo se escribe en las ranuras que la guardan.
- **Encuentros fijos, regalos e intercambios:** «Randomizar formas» (1) y «Permitir formas de combate y fusiones» (0). Los tres iniciales se quedan en la forma 0, porque el modelo de la escena de elección es el de la especie. En los encuentros fijos, «Conservar Zacian, Zamazenta y Eternatus de la historia» (1): pkNX tampoco los cambia, porque cambiar a Eternatus cuelga el combate final.
- **Formas que nunca se colocan:** las que solo existen en combate o requieren un objeto (Zen de Darmanitan, Corona de Zacian y Zamazenta, Eternamax, núcleos de Minior, Zygarde completo, Ash-Greninja, Pikachu y Eevee compañeros). Las demás salen de la tabla de datos del juego: solo las formas presentes.
- **Progressive BST:** la forma también tiene que caer en el tramo de BST del nivel; si ninguna cae, se usa la forma 0.
- **Pokémon que se pueden conseguir:** la lista de especies sigue siendo la de las presentes en el juego, igual que el resto de opciones. Que una especie esté en la tabla no demuestra que su modelo y su combate funcionen en la partida: eso se queda para los beta testers.
- **Recetas anteriores:** no llevan estas opciones y conservan la forma 0 y los legendarios de la historia sorteados, como antes.

## Dinamax y Gigamax de los entrenadores

- «Quitar Gigamax a los entrenadores»: borra la marca de Gigamax (byte `0x09` del Pokémon del entrenador, como `CanGigantamax` de pkNX). Los líderes pueden seguir dinamizando, pero sin forma Gigamax.
- «Quitar Dinamax a los entrenadores»: también borra la marca de Dinamax (bit 31 de `0x1C`, `CanDynamax` de pkNX), así que ningún entrenador dinamiza.
- Las dos están desactivadas por defecto y las recetas anteriores no las incluyen. Comprobado en los archivos de Espada y Escudo; falta confirmar en el juego que el combate del estadio funciona sin Dinamax.

### Quitar la mecánica de afecto

- El grupo «Dinamax, afecto y mochila» del editor de entrenadores tiene «Quitar la mecánica de afecto en combate». La casilla parte del estado del proyecto, y desmarcarla restaura el afecto.
- Es un parche del ejecutable (solo Espada y Escudo 1.3.2): la función que lee la amistad en combate (`.text` 0x7FA2D0, la misma dirección en los dos juegos, localizada en cada uno por su firma) devuelve siempre 0, como hace el propio juego en los combates donde desactiva el afecto.
- Desaparecen aguantar un golpe, curarse un estado, esquivar, los críticos por amistad y los mensajes de amistad en combate. Retribución y Frustración no usan esa función.
- Se exporta como parche IPS32 con el nombre del Build ID:
  - Ryujinx: `exefs/<BuildId>.ips` dentro del mod;
  - Atmosphère: `atmosphere/exefs_patches/DefinitiveRandomizer/<BuildId>.ips`.
- Si también está activa «Aceptar cualquier Pokémon en los intercambios», los dos parches van en ese mismo archivo, porque Ryujinx lee un solo `<BuildId>.ips` por mod.
- No modifica `exefs/main` ni el runtime de PokeFeur. Queda en el historial, la receta (`runtime.affection`) y Profile V2 (`nx.runtime.affection`), y se puede deshacer. Si el ejecutable no tiene los bytes esperados, no se aplica.
- Comprobado en los archivos de Espada y Escudo: bytes originales, diez llamadas, parche que solo cambia dos instrucciones, exportación y reproducción. Falta probarlo en el juego.

### Mecánicas y nombres de lugares

- «Mecánicas» tiene una tarjeta por función del módulo y cada una abre su página. Los controles son los de siempre: la vista previa, las recetas y lo que se añade al mod no cambian.
- Los encuentros, los objetos del mapa y las tiendas se llaman por su lugar. El nombre sale de los textos del juego (`place_name_indirect`): la tabla de encuentros lleva al lugar directamente o a través de los puntos de aparición. El archivo de tiendas no dice dónde está cada una, así que su nombre es lo que vende en el juego original.

### Sin mochila contra entrenadores

- «Sin mochila contra entrenadores», junto a la casilla del afecto. Parte del estado del proyecto, y desmarcarla la devuelve. Solo Espada y Escudo 1.3.2.
- La función que prepara el menú del combate (`.text` 0x802C70) ya oculta la mochila en la torre y entre jugadores; el parche cambia tres instrucciones (`.text` 0x802DCC) para incluir a los entrenadores. Salvajes e incursiones quedan igual. La función es idéntica en los dos juegos y la comparación aparece una sola vez.
- Va en el mismo `<BuildId>.ips` que los demás parches. Queda en el historial, la receta (`runtime.trainer-bag`) y Profile V2 (`nx.runtime.trainer-bag`), y se puede deshacer.
- Comprobado en los dos programas con `--swsh-trainer-bag-real` y por emulación. Falta probarlo en el juego.

### Evoluciones a su nivel, reemplazo por zona y dobles por grupo

- Entrenadores: «No usar evoluciones antes de su nivel», «Forzar la fase intermedia desde el nivel» y «Combates dobles en» (todos, jefes, también rivales, o solo normales).
- Salvajes: «No usar evoluciones antes de su nivel» y un reemplazo por zona, que comparten los visibles, los ocultos y todos los climas.
- Las etapas salen de las evoluciones del proyecto. Con las opciones apagadas, el resultado y la receta son los de antes. Comprobado con `--swsh-stages-real`.

### Intercambios que aceptan cualquier Pokémon

- El editor de intercambios tiene el grupo «Pokémon pedido» con «Aceptar cualquier Pokémon en los intercambios». Parte del estado del proyecto, y desmarcarlo vuelve a pedir la especie original. Solo Espada y Escudo 1.3.2.
- RomFS: cada registro de `field_trade.bin` pide la especie 0 y la forma 255. Son los comodines del propio filtro del juego: con especie 0 se salta la comparación de especie, y la forma 255 pasa a 28 internamente, que salta la de forma. La naturaleza (25) y el género (0) ya eran comodines y no se tocan, igual que el Pokémon que da el NPC.
  - Los registros que no tienen alguno de los dos campos se copian al final del archivo con una vtable que sí los tiene (solo contienen escalares).
  - Se aplica al exportar, sobre el archivo final, así que funciona igual con o sin aleatorizar los intercambios y en cualquier orden.
- ExeFS: el filtro (`.text` 0xAC8500, la misma dirección y los mismos bytes en los dos juegos) solo rechaza huevos y datos corruptos cuando la especie pedida no es 0. Con el comodín los dejaría pasar. Se intercambian dos instrucciones (`.text` 0xAC872C) para que ese rechazo vaya siempre primero:
  - con una especie, el resultado es idéntico al original;
  - con el comodín, los huevos y los datos corruptos siguen rechazados.
- Queda en el historial, la receta (`runtime.trade-any`) y Profile V2 (`nx.runtime.trade-any`), y se puede deshacer. Si el ejecutable no tiene los bytes esperados, no se aplica.
- Limitaciones:
  - los diálogos siguen nombrando la especie original;
  - los intercambios de los DLC (con grupos dinámicos) no están en este archivo y no cambian;
  - si otra función del juego activara el mismo filtro sin ningún requisito, ahora también excluiría los huevos.
- Comprobado en los archivos de Espada y Escudo: instrucciones del filtro, parche que solo cambia el orden de las dos ramas (mismos destinos), 23 registros con comodines y el resto de campos intactos, exportación, IPS combinado con el afecto, reproducción y orden indiferente respecto a la aleatorización. Falta probarlo en el juego.

### Naturalezas y EV de los entrenadores

- El editor de entrenadores tiene el grupo «Naturalezas y EV» (de PokeFeur): «Randomizar naturalezas» (0) y «Randomizar EV (508 en total, máximo 252 por estadística)» (0).
- La naturaleza es una de las 25. Los EV se reparten de 4 en 4 hasta 508, sin pasar de 252 en ninguna estadística.
- Las recetas anteriores no cambian. Comprobado en los archivos de Espada y Escudo; falta probarlo en el juego.


## Template de evoluciones

- El editor de evoluciones de Espada/Escudo tiene el botón «Template de evoluciones» de 3DS. Por defecto usa `custom_balance_templates/evolutions_gen8.csv`, y acepta cualquier CSV con el mismo formato.
- Como en 3DS, se conservan las evoluciones originales y se añaden o actualizan las rutas del CSV. Ejemplos:
  - las evoluciones por intercambio también suben de nivel;
  - las de intercambio con objeto suben de nivel con ese objeto equipado, de día o de noche;
  - las que exigen un movimiento o un compañero suben a un nivel fijo.
- `evolutions_gen8.csv` es el de Gen7 con tres ajustes:
  - Mime Jr. evoluciona a Mr. Mime de Galar (forma 1);
  - Magneton, Nosepass y Charjabug no se tocan, porque en Espada/Escudo ya evolucionan con Piedra Trueno;
  - las especies que no están en el juego se omiten y se avisan.
- Las rutas viajan con el historial y la receta, así que reproducirlas no necesita el CSV.
- Las evoluciones por amistad y las nuevas de Gen8 (Sirfetch'd, Runerigus, Alcremie, Urshifu) se mantienen, igual que en el template de 3DS. Tampoco hay en 3DS una opción para conservar familias al randomizar evoluciones.

### Evoluciones difíciles

- Debajo de las opciones de 3DS, el editor de evoluciones de Espada/Escudo tiene el grupo «Evoluciones difíciles» (de PokeFeur):
  - «Evoluciones por amistad → por nivel» (0) con su nivel (20). Amistad pasa a subir de nivel, la de día a nivel de día y la de noche a nivel de noche. Sylveon (afecto y tipo de movimiento) también.
  - «Evoluciones especiales → por nivel» (0) con su nivel (35). Afecta a Belleza, lugares, consola invertida, Siniestro en el equipo, lluvia, golpes críticos, PS perdidos y girar.
- Un método que ya tiene su propio nivel lo conserva (Inkay 30, Pancham 32, Goomy 50). No cambian los destinos, las torres de Urshifu, las piedras ni las evoluciones por nivel. No se aplica con «Evolucionar cada nivel».
- Las recetas anteriores no cambian. Comprobado con la suite sintética; falta probarlo en el juego.

## Niveles de salvajes

- El editor de encuentros tiene el grupo «Niveles de salvajes» con «Nivel de los salvajes (%)» (100, de 1 a 1000), como el porcentaje de entrenadores.
- Multiplica los niveles mínimo y máximo de las tablas de visibles y ocultos dentro de las zonas elegidas, con redondeo y límite de 1 a 100. Se aplica antes de sortear las especies, así que el BST progresivo usa el nivel final. Funciona también sin randomizar especies.
- No cambia incursiones, estáticos ni regalos. Las recetas anteriores no tocan los niveles. Comprobado en los archivos de Espada y Escudo; falta probarlo en el juego.

## Incursiones Dinamax

- El editor de encuentros tiene el grupo «Incursiones Dinamax», con tres opciones: «Randomizar incursiones Dinamax» (0), «Mantener BST similar en incursiones» (1) e «Incluir legendarios en incursiones» (0).
- Cambia solo `nest_hole_encount.bin`, dentro de `data_table.gfpak`, y edita en su sitio con las reglas de pkNX («Randomize Raids»):
  - especies presentes, con el filtro de generaciones del editor;
  - forma sorteada con las opciones de formas;
  - habilidad 1, 2 u oculta;
  - género aleatorio;
  - sin Gigamax.
- No cambian las probabilidades por estrellas ni los niveles.
- Comprobado en los archivos de Espada y Escudo; falta probarlo en el juego.

### Recompensas de incursión

- Mismo grupo, dos opciones más: «Randomizar recompensas de incursión (las DT siguen siendo DT)» (0) y «Quitar caramelos Exp. y raros de las recompensas» (0). Se pueden usar sin randomizar las especies.
- Cambian solo `nest_hole_drop_rewards.bin` y `nest_hole_bonus_rewards.bin`, dentro de `data_table.gfpak`, como «Raid Rewards» de pkNX:
  - cada objeto pasa a uno de la lista de objetos permitidos, y una DT pasa a otra DT;
  - sin caramelos: los Caramelos Exp. XS a XL y los Caramelos Raros se cambian por otros objetos y nunca salen al randomizar; el resto queda igual.
- Se conservan las probabilidades y cantidades por estrellas. El Caramelo Dinamax no se considera caramelo de experiencia.
- Las recetas anteriores no tocan las recompensas. Comprobado en los archivos de Espada y Escudo; falta probarlo en el juego.

## Aventuras Dinamax

- El editor de encuentros tiene el grupo «Aventuras Dinamax»: «Randomizar Aventuras Dinamax (los legendarios se mantienen)» (0) y «Mantener BST similar en Aventuras Dinamax» (1).
- Cambia solo `bin/appli/chika/data_table/underground_exploration_poke.bin` (Nieves de la Corona), con las reglas de pkNX y algunas más seguras:
  - los legendarios del final (captura única) no cambian;
  - el resto pasa a especies presentes y no legendarias;
  - forma solo donde la tabla tiene ese campo;
  - sin Gigamax;
  - los cuatro movimientos son los últimos que aprende por nivel a su nivel, y no entran especies con menos de cuatro.
- Una fila guardada con menos de cuatro movimientos (Ditto) no tiene sitio para los otros y se deja como está.
- Las recetas anteriores no la tocan. Comprobado en los archivos de Espada y Escudo, también exportando con el proyecto; falta probarlo en el juego.

## Perfiles

- La entrada «Perfiles» del menú izquierdo sustituye a «Global Template» y tiene el mismo diseño que en 3DS: pestañas «Mis perfiles» y «Receta clásica (Global Template)».
- «Mis perfiles» usa la misma biblioteca que 3DS y muestra solo los perfiles de Espada/Escudo del juego abierto, con las pestañas «Mi biblioteca» y «Oficiales». El catálogo oficial todavía no incluye Espada/Escudo.
- Se puede crear un perfil desde el historial, importarlo, planificarlo con su semilla maestra, aplicarlo al proyecto, exportarlo y retirarlo de la biblioteca. Solo «Aplicar al proyecto» cambia el proyecto.
- «Batch ROM Builder» sigue en su entrada y también acepta perfiles.

## Combate sorpresa y páginas del runtime

- El combate sorpresa está en el editor de Encuentros, en el grupo «Combate sorpresa»: la casilla «Activar randomizado sorpresa» y los modos del Pokémon visible y del Pokémon de combate. Se prepara y se aplica con la misma propuesta que los salvajes.
- El menú izquierdo ya no tiene la entrada «Encuentros · combate sorpresa».
- «Level caps y EXP» y «Mecánicas y herramientas» muestran solo su sección, sin pestañas internas. Debajo quedan, plegadas, la vista previa de la configuración y «Runtime y recetas».
- Las tres partes comparten la configuración del runtime: cada página muestra la que haya en la sesión al entrar.

## Progressive Move Power

- La pestaña «Movimientos y reglas» de Entrenadores tiene las mismas opciones que en 3DS: «Progressive Move Power», con la tabla editable de potencia por nivel, y «Garantizar al menos un movimiento ofensivo».
- El filtro es el mismo que en 3DS y usa los datos de movimientos de la extracción, con los cambios de la sesión incluidos.
- Un Pokémon sin movimientos usa en el juego sus cuatro últimos movimientos aprendidos: el filtro trabaja sobre esos y, si alguno se sale de la tabla, escribe el conjunto final.
- Sin la opción, las recetas anteriores no cambian.

## Estado del cierre (SWSH-010)

Paridad con el randomizador de 3DS que se puede hacer con los datos del juego:
- personales, movimientos, aprendizajes, MT/DT por especie, evoluciones con su template de Gen8, tiendas e intercambios;
- encuentros fijos, regalos (con el modelo de los iniciales) y formas;
- entrenadores con BST progresivo, equipos, formas, Dinamax y Gigamax;
- salvajes visibles y ocultos, objetos del suelo e incursiones Dinamax;
- historial con deshacer y rehacer, perfiles V2 de Switch y Batch por perfil.

Fuera de alcance, porque exige cambiar el ejecutable (ExeFS) y no hay método validado: quitar el afecto (la amistad en combate).

No se cambia el movimiento que enseña cada MT o DT (está en el ejecutable). No es necesario: la aleatoriedad ya está en qué disco hay en cada sitio del suelo y en qué Pokémon puede aprender cada MT/DT.

Comprobaciones de cierre, solo con archivos y sin probar en el juego:
- `--swsh-e2e-real` en Espada y Escudo: todos los motores, exportado como perfil V2, Batch de 2 ROMs y análisis de los archivos; la receta registrada reproduce la ROM byte a byte;
- `--swsh-legacy-engines` compilado desde `main` y desde la rama da las mismas huellas con las opciones anteriores, salvo el `placement.gfpak` que añade la corrección de los modelos de los iniciales.

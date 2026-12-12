# SWSH — Aceptar cualquier Pokémon: investigación bloqueada

SWSH-002-TRADE / TRADE-RE / TRADE-RE2, sobre la candidata MT aprobada técnicamente. **La opción no está implementada ni habilitada en ninguna edición.** La ruta habitual de confirmación y un prototipo binario de diálogos están acreditados dentro de los límites siguientes; falta cerrar la alcanzabilidad completa del selector. No se ha aplicado ningún parche ni cambiado archivos originales del juego.

## Hallazgos acreditados

`bin/script_event_data/field_trade.bin` contiene 23 registros en cada extracción 1.3.2 examinada. La especie entregada por el NPC es `Species` (campo 8); la solicitada es `RequiredSpecies` (18), acompañada de `RequiredForm` (17), `RequiredNature` (19) y un requisito adicional de género (20; véase TRADE-RE). Son dominios distintos. El editor `SwordShieldDataSection.Trades` actual modifica las ofertas, no permite aceptar cualquier especie.

El script RomFS `bin/script/amx/field_trade.amx` contiene llamadas a `PokePartyGetCount`, `CallFieldTradeBox_` y `CallFieldTradeDemo_`. El flujo inspeccionado consulta una marca de intercambio completado, comprueba el resultado de `PokePartyGetCount(2,0)` frente a 1, llama al selector y después a la ejecución nativa, y marca el intercambio completado. No se interpreta ese parámetro de conteo como garantía de «Pokémon utilizables» sin acreditar su semántica.

La función nativa del selector lee los campos de especie, forma y naturaleza solicitados y construye un filtro. Se ha localizado por registro de funciones en ambos ejecutables, con direcciones distintas: no se trasladaron offsets entre ediciones. **Esto no demuestra que cero sea un comodín.** Falta acreditar el predicado consumidor, los valores centinela y el resto de condiciones de seguridad.

Los enlaces de script apuntan al banco `script/field_trade.dat`. Los diálogos de petición siguen siendo específicos; el lector de textos Switch del proyecto es de lectura, no un escritor de diálogos acreditado que preserve sus controles e identidades. Una tabla editada sin actualizar selector y diálogo no cumpliría el objetivo.

## Decisión por variante

| Variante | Estado |
|---|---|
| Espada 1.3.2, juego base | Inventario y ruta de restricción localizados; accept-any bloqueado. |
| Escudo 1.3.2, juego base | Inspección independiente; accept-any bloqueado. |
| Isla de la Armadura / grupo de intercambios regionales | Registros y selección dinámica presentes; disponibilidad, repetición y diálogos necesitan acreditación propia. Bloqueado. |
| Nieves de la Corona y otras revisiones | Cobertura no acreditada; no habilitada. |
| Intercambios en línea | Fuera del alcance; no se modifican. |

La opción A (tabla RomFS) tiene ahora comodines demostrados. Su habilitación depende de cerrar la ruta de confirmación y los textos; no está justificado pasar a un parche nativo. No se reutilizan parches ARM de 3DS ni se declara compatibilidad de un hook nuevo con PokeFeur: no existe tal hook.

## TRADE-RE: predicado y límite de seguridad

En ambos ejecutables 1.3.2, `CallFieldTradeBox_` copia el filtro al evento; su actualización lo coloca en parámetros del selector +`0x144`. `0xA97360` enlaza esos parámetros y `0xAB6720` guarda el filtro en el selector +`0x5D0`. El consumidor es **VA relativa `0xAC8500`**, localizado separadamente en cada segmento. Son referencias de análisis, no offsets de parche.

| Requisito | Flujo nativo demostrado |
|---|---|
| Especie | Filtro +0: cero salta la comparación; cualquier otro valor exige igualdad. |
| Forma | Campo 17 = 255 deja el valor interno inicial 28; el predicado solo compara 0–27. Forma cero sí exige forma cero. |
| Naturaleza | Filtro +`0x14`: 25 omite la comparación; 0–24 exigen igualdad. |
| Campo 20 | Cero conserva el género interno 3 (sin comparación). Un valor no cero se copia: 1/2 exigen el género correspondiente, 3 omite la comparación. El acceso termina en los bits 2–3 del byte de género. |

El predicado con especie/formas comodín **admite por sí solo huevos y datos corruptos**. Una segunda función, `0xACF510`, en su modo normal comprueba que quede otro miembro de equipo con PS y sin marca huevo/corrupción; rechaza el seleccionado huevo/corrupto y formas no cero de 646/800/898. La misma función tiene un modo alternativo que permite huevos. Se han encontrado llamadas con ambos modos (`0xAA39F8` y `0xAA3A18`), pero **no se ha demostrado aún qué rutas de UI quedan alcanzables desde el intercambio NPC al eliminar los requisitos**. No se debe confundir comprobar esa función aislada con acreditar el flujo completo.

`PokePartyGetCount(2,0)` llega a `0x784850`: cuenta miembros no vacíos, no huevo y no corruptos; **incluye incapacitados**. La garantía de otro Pokémon con PS, cuando procede, pertenece a la confirmación, no a ese conteo del script.

El [harness de investigación](../../tools/research/swsh_trade_native_harness.py) ejecuta los cuerpos ARM64 originales en Unicorn con accesores de Pokémon/almacenamiento controlados. Verifica Build ID y hashes de segmentos/cabecera antes de ejecutar, rechaza dependencias no modeladas y comprueba fuentes intactas al terminar. Requiere archivos legítimos locales; no incluye recursos comerciales ni instala dependencias automáticamente.

Resultado: **64 casos Espada + 64 Escudo**, incluidos contraejemplos de huevos en el predicado y en el modo alternativo. No es ejecución del selector completo, intercambio del juego, mod, round-trip funcional ni validación jugable. No se cambian runner/CI ni los 48 casos sintéticos anteriores para presentar estos experimentos como pruebas ordinarias sin recursos.

Reproducción optativa con Python/Unicorn ya disponibles, un NSO legítimo y sus segmentos descomprimidos verificados (directorio de salida existente, JSON nuevo). Repetir por edición con sus propios archivos; identidades desconocidas se rechazan:

```text
python tools/research/swsh_trade_native_harness.py --edition sword --nso <main> --text <text.bin> --rodata <rodata.bin> --output <informe-nuevo.json>
```

Arquitectura preferida: `RequiredSpecies=0`, `RequiredForm=255`, requisitos adicionales intactos, **solo después** de demostrar que la confirmación legítima no puede omitirse/usar el modo permisivo en este contexto y de cerrar diálogos. Base bloqueada por esas condiciones; DLC dinámicos continúan bloqueados por sus condiciones propias. No se necesita todavía evaluar una nueva interacción de parches con PokeFeur.

Diálogos: la ruta de [TextFile de pkNX fijado](https://github.com/kwsch/pkNX/blob/d191cd0e5c05f2af81d9a41c1f1d82e6621b351a/pkNX.Structures/Text/TextFile.cs) permite trabajar con líneas binarias cifradas y flags. Reasignar `LineData` reconstruye offsets y longitudes, pero exige restaurar flags por separado. Una transformación específica deberá conservar líneas ajenas, tokens/variables, IDs e idiomas y comprobar reapertura. No se ha implementado ni acreditado esa transformación; `SwordShieldText.Read` continúa siendo solo lector.

## Validación disponible y límites

### Continuación focalizada RE2

El fragmento original de inicialización NPC fija **modo 2**. Al comparar la inicialización con requisitos originales y con comodines, solo cambian los bytes de especie/forma del filtro. `15B8190` es un acceso a **coordenadas de cuadrícula**, no un productor autónomo de decisiones de intercambio. `ABB6A0` despacha el modo 2/submodo de entrada 0 hacia `ABE660`; el menú habitual construido por `AC0E30` contiene acciones **26, 2, 6**. La acción 26 llega a `ACAD50` con argumento normal cero fijado por instrucciones originales en `AA39F8`. La acción 2 devuelve cancelación con estado 2. La acción 27/`AA3A18` pertenece al menú alternativo, ligado al modo 3.

**RE2-A sigue incompleta:** el campo de submodo de entrada +`68C` puede desviar el despacho hacia `ABD6B0`. Falta cerrar las condiciones que permiten sus transiciones (`AC7000`/`AC710C`, llamada desde `A9DE24`), los atajos de selección ya completada y el retorno completo de almacenamiento hacia el evento y `CallFieldTradeDemo_`. No se ha demostrado una ruta insegura alcanzable desde NPC; tampoco se ha probado su ausencia. El experimento no fuerza modo normal en el guard como sustituto de este análisis. Las condiciones de huevo/corrupción/PS/formas ya acreditadas no se volvieron a probar como si fueran hallazgos nuevos.

**RE2-B, prototipo binario:** diez idiomas por edición: English, French, German, Italian, JPN, JPN_KANJI, Korean, Simp_Chinese, Spanish y Trad_Chinese. Cada banco tiene 154 líneas y 155 etiquetas: `msg_field_trade_max` es un centinela, no una línea editable. Se identificaron las peticiones `_01`, confirmaciones `_02`, cancelación `_03`, finalización `_04` y conversación posterior `_05` de grupos base a–k. Cambiar solo `_01` dejaría referencias contradictorias a la especie original. Se mantienen `_06`, apodos, OT y todo el grupo DLC.

El [probe RE2](../../tools/research/swsh_trade_re2_probe.py) transforma en memoria esas **55 líneas**, usando prosa genérica y dos ofertas finales controladas (especies 25/133, nombres del banco local). Preserva flags, átomos de control/variables, saltos, ceros terminales y las **99 líneas ajenas** como ciphertext idéntico; conserva `.tbl` completo. La reapertura y el round-trip sin cambios son exactos en los veinte bancos. Las cuarenta variantes de salida no se guardan ni exportan. El prototipo no está conectado a la captura del borrador final del randomizador de ofertas y no acredita todas sus formas/nombres ni el ajuste visual de las traducciones. Ruby y estructuras desconocidas se rechazan explícitamente.

Se cotejaron los once grupos base de cada edición con los hashes de apodo/OT del inventario aceptado y con las seis claves contiguas de mensajes del volcado AMX existente (22 enlaces, sin volver a descompilar). Se conserva el requisito de confirmar la activación concreta de actores/variantes al habilitar una operación productiva.

Validación nueva: **10 comprobaciones ARM64 por edición**, **8 pruebas sintéticas** de controles opacos/variables con parámetros cero, flags desconocidos, conservación de líneas, estructuras incompatibles y límites; **20 bancos reales / 40 transformaciones en memoria**. Los 128 casos ARM64 anteriores y los cinco rechazos de TRADE-RE se reutilizan como evidencia aceptada y no se repitieron. El runner focalizado anterior sigue dando **48 TRADE y 90 MT aprobadas**. No hay build C# nuevo, prueba del selector completo, round-trip accept-any ni validación jugable.

```text
python -m unittest discover -s tools/research -p test_swsh_trade_re2_probe.py -v
python tools/research/swsh_trade_re2_probe.py --edition sword --nso <main> --text <text.bin> --rodata <rodata.bin> --romfs <romfs> --output <informe-nuevo.json>
```

**Decisión RE2:** conservar A (RomFS) como candidata, sin habilitar ninguna variante ni integrar una opción incompleta en preview/historial/Global/Batch. Se cumple el criterio de detención de la investigación focalizada. El siguiente relevo debe empezar por `ABD6B0`, las transiciones de +`68C` y el retorno indicado; reutilizar todos los hallazgos y probes existentes. No iniciar un hook global ni repetir inventarios o el predicado.

`--swsh-trade-any-only` contiene comprobaciones sintéticas de separación petición/oferta, conservación de atributos y requisitos, determinismo del randomizador de ofertas existente, compatibilidad de ofertas + MT en overlay/Global/Batch, preview obsoleto, rechazo de `AcceptAny` no soportado y conservación de fuentes. **No es una prueba de aceptación de otra especie.**

`--swsh-trade-any-probe <extracción> <informe JSON nuevo>` inventaría recursos reales en lectura, contrasta los 23 registros con el editor, verifica las llamadas nativas y las huellas de las fuentes y captura el editor actual fuera de pantalla. No exporta un mod accept-any ni acredita comportamiento jugable. Su JSON/PNG debe conservarse fuera del repositorio público.

No hay round-trip funcional accept-any: falta una transformación admitida. Se conserva la acreditación de MT y se ejecuta su suite focalizada. Los resultados concretos pertenecen a los logs/PR de esta misión.

## Condiciones para desbloquear

1. Cerrar el flujo entre el resultado de UI y las llamadas de confirmación normal/alternativa desde el contexto NPC. El predicado, los comodines y las dos modalidades ya están localizados: no repetir ese análisis ni los inventarios. El harness de accesores controlados no sustituye esta acreditación.
2. Resolver los enlaces NPC/área/versión y el ciclo de disponibilidad/completado, especialmente en DLC. Mantener las marcas y los intercambios de un solo uso.
3. Acreditar un escritor de diálogos que preserve IDs y controles o una alternativa RomFS igualmente comprobada. La petición debe ser genérica y la oferta reflejar el estado final del borrador.
4. Elegir entonces RomFS/script o un parche nativo con firmas, huellas y compatibilidad de runtime verificadas. Solo después implementar preview/historial/Global/Batch como una operación determinista separada, sin consumir RNG de ofertas.

La futura opción seguirá desactivada por defecto. No se añade ahora a recetas, perfiles ni controles como si estuviera disponible.

## Referencias

- [Esquema EncounterTradeArchive de pkNX](https://github.com/kwsch/pkNX/blob/d191cd0e5c05f2af81d9a41c1f1d82e6621b351a/FlatBuffers/SWSH/Schemas/EncounterTradeArchive.fbs), GPL-3.0: estructura de datos, no semántica de aceptación.
- [EditorSWSH de pkNX](https://github.com/kwsch/pkNX/blob/d191cd0e5c05f2af81d9a41c1f1d82e6621b351a/pkNX.WinForms/MainEditor/EditorSWSH.cs): separación de requisitos/ofertas y ajuste de diálogos.
- [swsh-pawn-decomp](https://github.com/lincoln-lm/swsh-pawn-decomp/tree/d35b78e854ce97ce6a93e357bc717c890129d4e7): herramienta externa de investigación AMX, no incorporada al producto. Los resultados se contrastaron con archivos de cada extracción, sin copiar scripts comerciales al repositorio.

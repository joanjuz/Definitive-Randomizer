# SWSH — Aceptar cualquier Pokémon: investigación bloqueada

SWSH-002-TRADE / TRADE-RE, sobre la candidata MT aprobada técnicamente. **La opción no está implementada ni habilitada en ninguna edición.** El predicado y sus comodines están localizados; falta acreditar la ruta de confirmación del intercambio NPC y la transformación de diálogos. No se ha aplicado ningún parche ni cambiado tablas, scripts, textos o ejecutables.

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

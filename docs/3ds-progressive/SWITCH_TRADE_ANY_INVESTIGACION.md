# SWSH — Aceptar cualquier Pokémon: investigación bloqueada

SWSH-002-TRADE, sobre la candidata MT aprobada técnicamente. **La opción no está implementada ni habilitada en ninguna edición.** La investigación no acredita todavía una transformación segura que acepte una especie distinta conservando todos los filtros legítimos. No se ha aplicado ningún parche ni cambiado tablas, scripts, textos o ejecutables.

## Hallazgos acreditados

`bin/script_event_data/field_trade.bin` contiene 23 registros en cada extracción 1.3.2 examinada. La especie entregada por el NPC es `Species` (campo 8); la solicitada es `RequiredSpecies` (18), acompañada de `RequiredForm` (17), `RequiredNature` (19) y un requisito adicional de significado incompleto (20). Son dominios distintos. El editor `SwordShieldDataSection.Trades` actual modifica las ofertas, no permite aceptar cualquier especie.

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

No está resuelto si bastará RomFS o si hará falta una modificación nativa. Una edición de la tabla podría bastar **si** se prueban los centinelas del filtro existente; en caso contrario habría que investigar script/selector o una modificación nativa específica. No se añade un parche especulativo ni se reutilizan los parches ARM de 3DS. Tampoco se declara compatibilidad de un hook nuevo con PokeFeur: no existe tal hook en esta entrega.

## Validación disponible y límites

`--swsh-trade-any-only` contiene comprobaciones sintéticas de separación petición/oferta, conservación de atributos y requisitos, determinismo del randomizador de ofertas existente, compatibilidad de ofertas + MT en overlay/Global/Batch, preview obsoleto, rechazo de `AcceptAny` no soportado y conservación de fuentes. **No es una prueba de aceptación de otra especie.**

`--swsh-trade-any-probe <extracción> <informe JSON nuevo>` inventaría recursos reales en lectura, contrasta los 23 registros con el editor, verifica las llamadas nativas y las huellas de las fuentes y captura el editor actual fuera de pantalla. No exporta un mod accept-any ni acredita comportamiento jugable. Su JSON/PNG debe conservarse fuera del repositorio público.

No hay round-trip funcional accept-any: falta una transformación admitida. Se conserva la acreditación de MT y se ejecuta su suite focalizada. Los resultados concretos pertenecen a los logs/PR de esta misión.

## Condiciones para desbloquear

1. Identificar y comprobar el predicado que consume el filtro del selector en cada Build ID, incluidos especie, forma, naturaleza, huevos y restricciones de equipo/seguridad. Probar una especie distinta; no sustituir esa prueba por editar la tabla.
2. Resolver los enlaces NPC/área/versión y el ciclo de disponibilidad/completado, especialmente en DLC. Mantener las marcas y los intercambios de un solo uso.
3. Acreditar un escritor de diálogos que preserve IDs y controles o una alternativa RomFS igualmente comprobada. La petición debe ser genérica y la oferta reflejar el estado final del borrador.
4. Elegir entonces RomFS/script o un parche nativo con firmas, huellas y compatibilidad de runtime verificadas. Solo después implementar preview/historial/Global/Batch como una operación determinista separada, sin consumir RNG de ofertas.

La futura opción seguirá desactivada por defecto. No se añade ahora a recetas, perfiles ni controles como si estuviera disponible.

## Referencias

- [Esquema EncounterTradeArchive de pkNX](https://github.com/kwsch/pkNX/blob/d191cd0e5c05f2af81d9a41c1f1d82e6621b351a/FlatBuffers/SWSH/Schemas/EncounterTradeArchive.fbs), GPL-3.0: estructura de datos, no semántica de aceptación.
- [EditorSWSH de pkNX](https://github.com/kwsch/pkNX/blob/d191cd0e5c05f2af81d9a41c1f1d82e6621b351a/pkNX.WinForms/MainEditor/EditorSWSH.cs): separación de requisitos/ofertas y ajuste de diálogos.
- [swsh-pawn-decomp](https://github.com/lincoln-lm/swsh-pawn-decomp/tree/d35b78e854ce97ce6a93e357bc717c890129d4e7): herramienta externa de investigación AMX, no incorporada al producto. Los resultados se contrastaron con archivos de cada extracción, sin copiar scripts comerciales al repositorio.

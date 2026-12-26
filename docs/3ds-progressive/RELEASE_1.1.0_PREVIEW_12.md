# Definitive Randomizer v1.1.0-preview.12 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.12**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Incluye todo lo de la [1.1.0-preview.11](RELEASE_1.1.0_PREVIEW_11.md) y, por tanto, lo de las versiones anteriores y de la estable 1.0.0. Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.12

- **Menos espacio:** el motor original, que usan el Batch clásico, los Global Template y el recordador de movimientos de Ultrasol/Ultraluna, ya no lleva su propia copia de .NET. Comparte la del programa y las mismas plantillas. La carpeta `LegacyBatch` desaparece.
- Los resultados no cambian: con la misma semilla se generan los mismos archivos que en la preview.11.

## Instalación

- Extrae el ZIP en una carpeta nueva. Si lo extraes encima de una versión anterior, la carpeta `LegacyBatch` antigua queda sin uso y puedes borrarla.
- Si habías editado a mano los archivos de `LegacyBatch/Templates`, pasa esos cambios a `Templates`.

## Riesgos y limitaciones

- Siguen vigentes las limitaciones de la preview.11. Consulta también [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@

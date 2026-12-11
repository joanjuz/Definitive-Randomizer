# Espada/Escudo — MT del suelo

SWSH-002-MT. Soporte acotado a ubicaciones inventariadas del juego base 1.3.2, con exportación de mods; pendiente de validación jugable. No habilita DLC.

## Uso

En **Field Items → Randomizar**, activar **Randomizar MT del suelo**. La casilla está desactivada por defecto y funciona con **Randomizar visibles** y **Randomizar ocultos** desactivados. El alcance de la vista permite todas las áreas o las filtradas/seleccionadas, conservando la selección explícita. Las áreas conocidas sin MT pueden acompañar otras áreas: cada categoría activa procesa sus propias ubicaciones elegibles. Una petición exclusivamente de MT sin ninguna ubicación elegible se rechaza. Las áreas desconocidas, los recursos de área ausentes y la selección de áreas con MT fuera de la cobertura acreditada (incluido DLC) se rechazan con diagnóstico.

Si una estructura que solo necesita el lector MT resulta incompatible, la sección de opciones muestra **MT no disponibles** y el motivo. Las funciones ordinarias de Field Items siguen disponibles cuando su propia lectura es válida. Solicitar MT en ese estado se rechaza expresamente; los errores de integridad, identidad o cambios del origen continúan bloqueando el proyecto.

La semilla del grupo MT admite enteros positivos; 0 solicita una nueva semilla. La propuesta muestra la semilla efectiva y las MT originales/resultantes como MT00–MT99, junto con ubicaciones elegibles, modificadas y protegidas. Si se combinan opciones, esa semilla es la de la operación combinada; los sorteos de MT tienen dominio independiente. Revisar la propuesta, aplicar al borrador y exportar un mod a una carpeta nueva. No se escriben las extracciones originales.

## Política de selección y conservación

- Solo modelo amarillo conocido, primer hash `Flags[0]`, objeto original MT, ubicación inventariada y patrón de evento/cantidad reconocido. El color amarillo también aparece en DT: no se considera prueba de que sea MT.
- Whitelist de **objetos** MT: 328–419, 618–620, 690–693 y 1230 (MT00). No son IDs de movimientos. Se excluyen todas las DT/TR, objetos ordinarios, claves y cristales Dinamax.
- Pool efectivo ordenado: únicamente MT presentes en `item_hash_to_index.dat` con correspondencia hash ↔ ID no ambigua. Cada ubicación recibe otra MT distinta de la original. Se permiten duplicados entre ubicaciones; no se promete conservar la disponibilidad de todas las MT.
- Menos de dos candidatas, estructuras incompatibles, alcances desconocidos o ausencia de ubicaciones seguras bloquean la operación. Las entradas amarillas no MT, hashes dudosos, ubicaciones no inventariadas y patrones de evento distintos se conservan/protegen.
- Se preservan flags posteriores, Items, Quantity, modelos, coordenadas, eventos, objetos rojos/ocultos y miembros no seleccionados. No cambia compatibilidad de máquinas ni movimientos enseñados. El pool general de objetos ordinarios permanece intacto.

## Semillas, historial y automatización

Algoritmo **`swsh-field-tms-splitmix64-v1`**, separado de los algoritmos existentes. Usa hash lógico área/zona/entrada, semilla y dominio MT; selección uniforme por rechazo para evitar sesgo de módulo. Misma entrada, configuración y semilla produce los mismos bytes. Añadir MT no cambia los sorteos de otros módulos con esa misma semilla; la opción desactivada no activa ninguna lectura/escritura MT adicional en el motor.

El historial/manifiesto registra algoritmo, semilla efectiva, áreas, pool, cantidades y SHA-256 de placement/tabla de hashes; la identidad Title ID/Build ID pertenece al proyecto exportado. Preview obsoleto o fuente alterada se rechazan. Se utiliza el mismo motor en UI, overlay, SwitchGlobal y Batch; una operación exclusivamente MT se registra como `gameplay.random`, sin fijar sus resultados como ediciones manuales.

Las recetas anteriores sin `FieldTms` lo interpretan como falso. **Global mantiene su política de generar una semilla nueva al ejecutar una receta**, y guarda la efectiva; cargar Global no promete reproducir exactamente una ejecución anterior. No se modifica Profile V2, History V3 ni dr-seed-1.

## Cobertura y validación

Se inventariaron por separado dos extracciones facilitadas, reconocidas como Espada y Escudo 1.3.2: 246 nombres de área y 254 miembros en cada placement. En cada una se encontraron 78 modelos amarillos: **36 MT elegibles en 17 áreas y 42 DT/TR protegidas**. Sus recursos placement y tabla de hashes resultaron idénticos; las identidades de ejecutable son distintas. Esto no certifica limpieza vanilla ni cobertura de todos los recursos del juego.

La lista de ubicaciones y el patrón conservador limitan esta primera versión. No se habilitan ubicaciones nuevas por compartir modelo. No se certifican licencias ni cobertura de Isla de la Armadura/Nieves de la Corona; tampoco MT de NPC, recompensas, tiendas u otros scripts. No se modifica runtime, NSO ni NPDM.

Pruebas automatizadas: `--swsh-field-tms-only`; componentes y capturas WPF en `--swsh-ui-only`. Probe real: `--swsh-field-tms-probe <extracción> <salida nueva>`, inventario/preview/diff completo/reapertura/exportación sin instalar. Estas comprobaciones no sustituyen la prueba en juego. Véase [runner](RUNNER_PRUEBAS.md#mt-de-campo-swsh).

## Validación jugable pendiente para el propietario

Con una copia del guardado y una extracción coherente 1.3.2, generar un mod de **solo MT**, registrar semilla y ubicaciones de la propuesta y mantenerlo aislado de otros mods que reemplacen placement. La instalación y ejecución las realiza el propietario.

1. Recoger una MT amarilla inventariada y comprobar que número/nombre coincide con la propuesta y difiere del original.
2. Confirmar que enseña su movimiento normal a una especie compatible; esta función no modifica compatibilidades.
3. Guardar/cargar, verificar inventario y estado de recogida; revisar eventos y acceso de la zona.
4. Comprobar una DT amarilla, objetos rojos y ocultos: deben conservar sus valores si solo se activó MT.
5. Repetir por edición y varias áreas, incluida Área Silvestre. No extender el resultado a DLC. Retirar el mod y reiniciar restaura los recursos del juego; el guardado puede conservar objetos ya recogidos.

No se ha realizado instalación ni ejecución del juego en esta misión.

## Procedencia

Estructuras referenciadas de pkNX, GPL-3.0, commit `d191cd0e5c05f2af81d9a41c1f1d82e6621b351a`: `EditorSWSH.cs`, `PlacementZoneFieldItemHolder.fbs`, `PlacementZoneHiddenItemHolder.fbs` y `Tables8.cs`. Se conservan las atribuciones existentes. No se incluyen datos ni archivos originales del juego.

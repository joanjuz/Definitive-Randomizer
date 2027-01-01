# Índice de documentación

Punto de entrada a `docs/3ds-progressive/`. Muchos documentos son **registros históricos** de una entrega: describen lo que se hizo en esa fecha y pueden haber quedado superados. Ante una discrepancia, prevalecen el código actual y el documento más reciente del módulo. Al añadir un informe nuevo, registrarlo aquí.

## Empezar aquí

| Tema | Documento vigente |
|---|---|
| Runner de pruebas y sus opciones | [RUNNER_PRUEBAS.md](RUNNER_PRUEBAS.md) |
| Integración X/Y: Player Level Caps general, Global/Batch, convivencia de parches, curva de Kalos, mínimo 5, clases y Better Movesets | [XY_INTEGRACION.md](XY_INTEGRACION.md) |
| Cronología X/Y: entrenadores reubicados por equipo original y firmas pendientes | [XY_CRONOLOGIA_AUDITORIA.md](XY_CRONOLOGIA_AUDITORIA.md) |
| Escalado de entrenadores X/Y versión 2: cronología de Kalos por evidencias, ventanas explícitas, modelo de equipo y comparación con la versión 1 | [ESCALADO_ENTRENADORES_XY_V2.md](ESCALADO_ENTRENADORES_XY_V2.md) |
| Evoluciones a su nivel, fase intermedia, dobles por grupo y un reemplazo por mapa en X/Y, OR/AS y séptima generación | [ETAPAS_Y_REEMPLAZO_POR_MAPA_3DS.md](ETAPAS_Y_REEMPLAZO_POR_MAPA_3DS.md) |
| Level Up Moves 3DS: escalar potencia según el nivel (orden, movimientos de estado y potencia variable, historial, recetas y Batch) | [LEVEL_UP_ESCALADO_POTENCIA.md](LEVEL_UP_ESCALADO_POTENCIA.md) |
| Entrenadores 3DS: Progressive Move Power (potencia máxima de movimientos según el nivel final, movimientos especiales, validación final y persistencia) | [PROGRESSIVE_MOVE_POWER.md](PROGRESSIVE_MOVE_POWER.md) |
| Player Level Caps X/Y: auditoría de partidas, rutas EXP/Caramelo Raro y bloqueos nativos | [PLAYER_LEVEL_CAPS_GEN6_XY.md](PLAYER_LEVEL_CAPS_GEN6_XY.md) |
| Persistent Items X/Y: investigación nativa protegida, perfiles observados y bloqueo de producción | [PERSISTENT_ITEMS_GEN6_XY.md](PERSISTENT_ITEMS_GEN6_XY.md) |
| Persistent Items X/Y: CFG acotado, escritores directos, snapshot y modelo de procedencia | [PERSISTENT_ITEMS_GEN6_XY_STATIC_DESIGN.md](PERSISTENT_ITEMS_GEN6_XY_STATIC_DESIGN.md) |
| Persistent Items X/Y: candidatos BNE→BHI / BEQ→B, aceptación X y validación Y separada | [PERSISTENT_ITEMS_GEN6_XY_TWO_GATES.md](PERSISTENT_ITEMS_GEN6_XY_TWO_GATES.md) |
| Persistent Items X/Y: aceptación jugable, instalador reversible, WPF y convivencia | [PERSISTENT_ITEMS_GEN6_XY_INTEGRATION.md](PERSISTENT_ITEMS_GEN6_XY_INTEGRATION.md) |
| Base espacial DS, fase visual 1: matrices CPUE/1 de solo lectura y caso T01 | [NDS_MAP_LAYOUT_PHASE1.md](NDS_MAP_LAYOUT_PHASE1.md) |
| Lienzo DS esquemático de eventos, fase visual 2 (solo lectura) | [NDS_MAP_CANVAS_PHASE2.md](NDS_MAP_CANVAS_PHASE2.md) |
| Terreno y obstáculos DS, fase visual 3 (colisión de `land_data`, solo lectura) | [NDS_MAP_TERRAIN_PHASE3.md](NDS_MAP_TERRAIN_PHASE3.md) |
| Mover NPC DS con el ratón, fase visual 4 (propuesta → previsualización → checkpoint) | [NDS_NPC_DRAG_PHASE4.md](NDS_NPC_DRAG_PHASE4.md) |
| Edición estructural de NPC DS, fase 5A (añadir, duplicar, copiar, pegar; checkpoint v2) | [NDS_NPC_STRUCTURAL_PHASE5A.md](NDS_NPC_STRUCTURAL_PHASE5A.md) |
| Estructuras DS, fase 5B (map props de `land_data`: posición e ID de modelo, solo lectura) | [NDS_MAP_PROPS_PHASE5B.md](NDS_MAP_PROPS_PHASE5B.md) |
| Edición de sectores DS, fase 5C (informe de factibilidad, sin código) | [NDS_SECTOR_EDIT_FEASIBILITY.md](NDS_SECTOR_EDIT_FEASIBILITY.md) |
| Rediseño del editor DS: diagnóstico con entrada real, referencia DSPRE, copia entre mapas y plan del renderer | [NDS_EDITOR_REDESIGN_PLAN.md](NDS_EDITOR_REDESIGN_PLAN.md) |
| NPC DS con comportamiento (enfermera, scripts compartidos), checkpoint v3 y diseño de entrenadores nuevos | [NDS_NPC_SCRIPTS_PHASE6.md](NDS_NPC_SCRIPTS_PHASE6.md) |
| Editor DS A1: «Añadir enfermera» funcional desde una plantilla real de la ROM (Platino) | [NDS_ANADIR_ENFERMERA_A1.md](NDS_ANADIR_ENFERMERA_A1.md) |
| Editor DS: edición de objetos de fondo, warps (destino validado) y activadores existentes, checkpoint v5 y proyecto con lector 3 (Platino) | [NDS_EVENTOS_OBJETOS_WARPS_ACTIVADORES.md](NDS_EVENTOS_OBJETOS_WARPS_ACTIVADORES.md) |
| Editor DS multigeneracional: perfil Gen4 de Diamante (ADAE/5) con el editor de Platino — mapa con texturas, NPC, visión de entrenadores, objetos, warps y activadores existentes; sin NPC nuevos | [NDS_EDITOR_GEN4_DIAMANTE.md](NDS_EDITOR_GEN4_DIAMANTE.md) |
| Editor DS multigeneracional: HeartGold (IPKE/0) con un adaptador de cabeceras propio — mapa con texturas (también interiores), NPC, visión de entrenadores, objetos, warps y activadores existentes; Poké Ball del suelo protegidas; sin NPC nuevos | [NDS_EDITOR_GEN4_HEARTGOLD.md](NDS_EDITOR_GEN4_HEARTGOLD.md) |
| Editor DS Gen5: Pokémon Negro (IRBO/0) con un lector propio — mapa con terreno texturizado, NPC y orientación de entrenadores, objetos, warps y activadores existentes; contratos `INdsEventData`/`INdsEventProfile` compartidos con Gen4 | [NDS_EDITOR_GEN5_NEGRO.md](NDS_EDITOR_GEN5_NEGRO.md) |
| Editor DS Gen5: Pokémon Blanco, edición española (IRAS/0), con el lector de Negro y perfil propio — tablas de mapa idénticas a Negro verificadas, scripts y textos propios | [NDS_EDITOR_GEN5_BLANCO.md](NDS_EDITOR_GEN5_BLANCO.md) |
| Editor DS Gen5: Pokémon Blanco 2 (IRDO/0) con el lector Gen5 y perfil propio — 615 mapas, límite de identificadores de mapa por número de cabeceras del juego | [NDS_EDITOR_GEN5_BLANCO2.md](NDS_EDITOR_GEN5_BLANCO2.md) |
| Perla (APAE/13), SoulSilver (IPGS/0) y Negro 2 (IRES/0): perfiles propios, perfiles oficiales del juego hermano y comprobaciones | [NDS_PERLA_SOULSILVER_NEGRO2.md](NDS_PERLA_SOULSILVER_NEGRO2.md) |
| Editor DS Gen5: edificios y árboles en la vista gráfica (paquetes `AB`, tabla de áreas, id big-endian, Z invertida), sombras translúcidas y selector de estación; solo lectura, Negro, Blanco y Blanco 2 | [NDS_GEN5_EDIFICIOS_ESTACIONES.md](NDS_GEN5_EDIFICIOS_ESTACIONES.md) |
| Editor DS: lectores NSBMD/NSBTX, recursos de mapa y render cenital por software (Platino) | [NDS_MAP_RENDER_LECTORES.md](NDS_MAP_RENDER_LECTORES.md) |
| Editor de mapas 3DS Gen6 (X/Y, OR/AS): zonas, matriz, rejilla de permisos y eventos, solo lectura | [MAPAS_3DS_GEN6.md](MAPAS_3DS_GEN6.md) |
| Recordador de movimientos: X e Y acreditados tras pruebas jugables independientes del propietario; perfiles por huellas, historial y deshacer | [MAPAS_GEN6_RECORDADOR.md](MAPAS_GEN6_RECORDADOR.md) |
| Editor de mapas 3DS Gen7 (Ultra Sol/Ultra Luna): mundos, matriz TR y modelos GFL2, solo lectura | [MAPAS_3DS_GEN7.md](MAPAS_3DS_GEN7.md) |
| Editor de mapas 3DS: orientación y visión de entrenadores existentes (Gen6 y Ultra Sol/Ultra Luna) | [MAPAS_3DS_ORIENTACION_ENTRENADORES.md](MAPAS_3DS_ORIENTACION_ENTRENADORES.md) |
| Editor de mapas 3DS: «Añadir enfermera» con el script de curación del Centro Pokémon (X/Y, OR/AS; Ultra Sol/Ultra Luna con el script común 5030 y el modelo en el paquete «AC» del área, probada en el juego) | [MAPAS_3DS_ENFERMERA.md](MAPAS_3DS_ENFERMERA.md) |
| Editor de mapas 3DS: zonas de captura funcionales en X/Y, OR/AS (aprobadas en el juego en X, Rubí Omega y Zafiro Alfa) y Ultra Sol/Ultra Luna (regiones de encuentro de ED y tablas EA; Ultra Luna aprobada en la Ruta 13); hierba visible solo en USUM: «Añadir hierba visible» en el editor (plantillas del juego, vista previa con el modelo real, historial), aprobada en el juego en Pueblo Lilii | [MAPAS_3DS_ZONAS_CAPTURA.md](MAPAS_3DS_ZONAS_CAPTURA.md) |
| Editor DS: orientación y alcance de visión de entrenadores existentes, capa de visión, checkpoint v4 y proyecto con lector 2 (Platino) | [NDS_ENTRENADORES_ORIENTACION_VISION.md](NDS_ENTRENADORES_ORIENTACION_VISION.md) |
| Detector universal de proyectos (B1): plataforma, juego y compatibilidad de una ruta, sin abrir nada; plan de B2 | [DETECTOR_PROYECTOS_B1.md](DETECTOR_PROYECTOS_B1.md) |
| Apertura universal de proyectos (B2): un único «Abrir proyecto» para DS, 3DS y Switch; conservación del proyecto anterior y recuperación 3DS tipada | [APERTURA_UNIVERSAL_B2.md](APERTURA_UNIVERSAL_B2.md) |
| Proyectos DS persistentes con autoguardado (requisito de 1.0.0): auditoría, arquitectura, formato `.drproj`, contrato de persistencia, mediciones y plan por PR | [PROYECTOS_DS_PERSISTENTES.md](PROYECTOS_DS_PERSISTENTES.md), [mediciones](PROYECTOS_DS_PERSISTENTES_MEDIDAS.md) |
| Editor de eventos Nintendo DS, fase 1: Platino CPUE/1, checkpoints y restauración | [NDS_EVENT_EDITOR_PHASE1.md](NDS_EVENT_EDITOR_PHASE1.md) |
| **Primera estable WPF (v1.0.0, en preparación, sin publicar):** guía para usuarios nuevos | [PRIMEROS_PASOS.md](PRIMEROS_PASOS.md) |
| Estable WPF: respaldo, Deshacer, recuperación de guardados y qué enviar al reportar | [RESPALDO_Y_RECUPERACION.md](RESPALDO_Y_RECUPERACION.md) |
| Estable WPF: matriz pública por juego (implementado, automático, archivos reales, en juego, no comprobado) | [COMPATIBILIDAD_PUBLICA.md](COMPATIBILIDAD_PUBLICA.md) |
| Estable WPF: limitaciones públicas y alcance excluido | [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md) |
| Estable WPF: pulido de interfaz (tutores, modo recordado, contraste, Inicio, Deshacer, Mega Ability Sync) | [PULIDO_ESTABLE_1.0.0.md](PULIDO_ESTABLE_1.0.0.md) |
| Balance Eris-Ultranova como paquete opcional (sin balance por defecto) | [PLANTILLAS_OPCIONALES_ERIS.md](PLANTILLAS_OPCIONALES_ERIS.md) |
| Estable WPF: notas v1.0.0 (rama `release/1.0`), todavía no publicada | [RELEASE_1.0.0.md](RELEASE_1.0.0.md) |
| Acceso anticipado: notas v1.1.0-preview.12 (mecánicas nuevas de Diamante Brillante/Perla Reluciente, evoluciones a su nivel y nombres de lugares) | [RELEASE_1.1.0_PREVIEW_12.md](RELEASE_1.1.0_PREVIEW_12.md) |
| Acceso anticipado: notas v1.1.0-preview.11 (compatibilidad con USUM Expansion y Boundless Black 2, beta) | [RELEASE_1.1.0_PREVIEW_11.md](RELEASE_1.1.0_PREVIEW_11.md) |
| Acceso anticipado: notas v1.1.0-preview.10 (opciones de Universal Randomizer y combates inversos en DS, paridad de Espada y Escudo) | [RELEASE_1.1.0_PREVIEW_10.md](RELEASE_1.1.0_PREVIEW_10.md) |
| Acceso anticipado: notas v1.1.0-preview.9 (crear un perfil desde una ROM, perfiles oficiales y Batch de DS) | [RELEASE_1.1.0_PREVIEW_9.md](RELEASE_1.1.0_PREVIEW_9.md) |
| Acceso anticipado: notas v1.1.0-preview.8 (anterior; perfiles oficiales de Espada/Escudo y corrección de su página de perfiles) | [RELEASE_1.1.0_PREVIEW_8.md](RELEASE_1.1.0_PREVIEW_8.md) |
| Acceso anticipado: notas v1.1.0-preview.7 (anterior; Espada/Escudo con las herramientas de 3DS, afecto, intercambios con cualquier Pokémon y opciones nuevas) | [RELEASE_1.1.0_PREVIEW_7.md](RELEASE_1.1.0_PREVIEW_7.md) |
| Acceso anticipado: notas v1.1.0-preview.6 (anterior; combates inversos OF-09/OF-10, complementos combinables en USUM, formas de salvajes Gen7) | [RELEASE_1.1.0_PREVIEW_6.md](RELEASE_1.1.0_PREVIEW_6.md) |
| Acceso anticipado: notas v1.1.0-preview.5 (anterior; perfiles oficiales, gestor de perfiles, Batch por perfil, guía de niveles y semillas reproducibles) | [RELEASE_1.1.0_PREVIEW_5.md](RELEASE_1.1.0_PREVIEW_5.md) |
| Acceso anticipado: notas v1.1.0-preview.4 (anterior; historial portátil, Trainer Scaling V2 de X/Y, Level Up y Move Power progresivos, garantía ofensiva) | [RELEASE_1.1.0_PREVIEW_4.md](RELEASE_1.1.0_PREVIEW_4.md) |
| Acceso anticipado: notas v1.1.0-preview.3 (anterior; incluye la integración X/Y) | [RELEASE_1.1.0_PREVIEW_3.md](RELEASE_1.1.0_PREVIEW_3.md) |
| Acceso anticipado: notas v1.1.0-preview.2 (anterior) | [RELEASE_1.1.0_PREVIEW_2.md](RELEASE_1.1.0_PREVIEW_2.md) |
| Acceso anticipado: notas v1.1.0-preview.1, sustituida por la preview.2 y nunca entregada | [RELEASE_1.1.0_PREVIEW_1.md](RELEASE_1.1.0_PREVIEW_1.md) |
| Líneas de versión: estable y acceso anticipado | [LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md) |
| Empaquetado: modos PRIVATE/PUBLIC y confirmación del commit del operador | [EMPAQUETADO_PRIVATE_PUBLIC.md](EMPAQUETADO_PRIVATE_PUBLIC.md) |
| Entrenadores DS: tarjetas, formatos explícitos, derivados y comparación con 3DS | [NDS_ENTRENADORES_PARIDAD.md](NDS_ENTRENADORES_PARIDAD.md) |
| Entrenadores: prueba jugable confirmada en Platino y guía de Ruta 202 | [NDS_ENTRENADORES_PRUEBA_PLATINO.md](NDS_ENTRENADORES_PRUEBA_PLATINO.md) |
| Candidato prerelease 0.15.0-preview.1: mentas Gen7 y distribución | [RELEASE_0.15.0_PREVIEW_1.md](RELEASE_0.15.0_PREVIEW_1.md) |
| Plan previo de mentas Gen7 USUM: referencia, licencia y aceptación | [MENTAS_GEN7_USUM_PLAN_20261105.md](MENTAS_GEN7_USUM_PLAN_20261105.md) |
| Mentas USUM fase 1: funcionalidad jugable confirmada, casos pendientes e iconos | [MENTAS_GEN7_USUM_FASE1.md](MENTAS_GEN7_USUM_FASE1.md) |
| Iconos de mentas USUM fase 1.1: fuentes, conversión, instalación y prueba visual | [MENTAS_GEN7_USUM_ICONOS_FASE11.md](MENTAS_GEN7_USUM_ICONOS_FASE11.md) |
| Mentas USUM fase 2: pools opcionales, distribución, Global Template y Batch | [MENTAS_GEN7_USUM_FASE2.md](MENTAS_GEN7_USUM_FASE2.md) |
| XY-MINT: investigación nativa X/Y, replays de naturaleza/estadísticas y contrato protegido de distribución | [MENTAS_GEN6_XY.md](MENTAS_GEN6_XY.md) |
| XY-MINT: candidato experimental X, handler ARM, instalación reversible y protocolo manual | [MENTAS_GEN6_XY_CANDIDATO.md](MENTAS_GEN6_XY_CANDIDATO.md) |
| XY-MINT: candidato independiente Y, composición de parches y opciones Global Template / Batch | [MENTAS_GEN6_XY_GLOBAL_BATCH.md](MENTAS_GEN6_XY_GLOBAL_BATCH.md) |
| Mentas USUM: compatibilidad por regiones y cambios acreditados | [MENTAS_GEN7_USUM_COMPATIBILIDAD.md](MENTAS_GEN7_USUM_COMPATIBILIDAD.md) |
| Mentas USUM: convivencia con otros parches de `Bag.cro` (anclas en lugar de archivo idéntico) | [MENTAS_GEN7_USUM_CONVIVENCIA_BAG.md](MENTAS_GEN7_USUM_CONVIVENCIA_BAG.md) |
| Definitive Game Data v1: exportación USUM e integración con Tracker | [Contrato técnico](../contracts/DEFINITIVE_GAME_DATA_V1.md) |
| Historial: habilitación de Deshacer tras verificar archivos | [HISTORY_UNDO_BUTTON_20261105.md](HISTORY_UNDO_BUTTON_20261105.md) |
| H2/H3: recuperación de guardados individuales | [H2_H3_GUARDADOS_INDIVIDUALES_20261104.md](H2_H3_GUARDADOS_INDIVIDUALES_20261104.md) |
| Corrección de carreras H2/H3 en transacciones de archivos | [CORRECCION_H2_H3_20261104.md](CORRECCION_H2_H3_20261104.md) |
| Reproducción determinista de carreras H2/H3 (registro histórico) | [REPRODUCCION_H2_H3_20261104.md](REPRODUCCION_H2_H3_20261104.md) |
| Última preview publicada (3DS, Espada/Escudo y Nintendo DS) | [RELEASE_0.14.0_PREVIEW_1.md](RELEASE_0.14.0_PREVIEW_1.md) |
| Estado de Espada/Escudo | [SWITCH_ESCUDO_VALIDACION_Y_COMBATES_DOBLES.md](SWITCH_ESCUDO_VALIDACION_Y_COMBATES_DOBLES.md) (estado más reciente) |
| Matriz de familias 3DS | [ESTADO_CANDIDATO_71.md](ESTADO_CANDIDATO_71.md) (histórico; contrastar con el código) |
| Rediseño visual WPF | [AUDITORIA_VISUAL_WPF.md](AUDITORIA_VISUAL_WPF.md) |
| Tablas: centrado, edición, secciones de estáticos y tablas verticales | [TABLAS_CENTRADO_EDICION_SECCIONES.md](TABLAS_CENTRADO_EDICION_SECCIONES.md) |
| Tiendas 3DS: lista de tiendas, inventario y acciones en tres columnas | [TIENDAS_3DS_DISPOSICION_VERTICAL.md](TIENDAS_3DS_DISPOSICION_VERTICAL.md) |
- Auditoría visual ampliada (4 juegos, 4 tamaños, herramientas, ventanas y diálogos) y arreglos: [AUDITORIA_VISUAL_AMPLIADA.md](AUDITORIA_VISUAL_AMPLIADA.md)
- Navegación y jerarquía: barra por grupos, buscador Ctrl+K, miga de pan, marcas de cambios, estado del proyecto en Inicio, Inspector por grupos, pasos de randomización, hubs en cuadrícula y tuteo: [REDISENO_NAVEGACION_JERARQUIA.md](REDISENO_NAVEGACION_JERARQUIA.md)
- Mejoras de la auditoría: Historial legible con filtros, deshacer con puntos de restauración, registro del randomizado, Evoluciones/Level Up/estáticos con nombres (y corrección de la naturaleza de los estáticos), primeros pasos, catálogo único de secciones y auditoría visual en el CI: [AUDITORIA_MEJORAS_20261103.md](AUDITORIA_MEJORAS_20261103.md)
- Nintendo DS: paridad de interfaz con 3DS (Level Caps y Move Rules, iniciales de 3 etapas, movimientos huevo, vistas Level Up, MT/tutores y Pokémon, Smart Items por generación, Level Up de 3DS en Espada/Escudo y corrección de Smart Items) y auditoría visual DS: [NDS_PARIDAD_INTERFAZ_3DS.md](NDS_PARIDAD_INTERFAZ_3DS.md)
- Escalado de entrenadores según la cronología de la historia (WikiDex) en XY, ORAS, Sol/Luna, DS y Espada; corrección de caps «Ace» en XY/ORAS: [ESCALADO_CRONOLOGIA_HISTORIA.md](ESCALADO_CRONOLOGIA_HISTORIA.md)
- Búsqueda en desplegables, copiar/pegar Pokémon de entrenador, estáticos desde 000, historial exportado como Global Template, aviso (no bloqueo) por SHA-256 distinto, combates de prueba antes de cada Totem y diagnóstico del movimiento Z: [MEJORAS_EDITOR_20261102.md](MEJORAS_EDITOR_20261102.md)
| Revisión de estabilidad más reciente | [REVISION_ESTABILIDAD_20261019.md](REVISION_ESTABILIDAD_20261019.md) |
| Motor heredado duplicado (app frente a LegacyBatch) | [AUDITORIA_MOTOR_DUPLICADO.md](AUDITORIA_MOTOR_DUPLICADO.md) |
| Compilación sin advertencias y advertencias tratadas como error | [COMPILACION_SIN_ADVERTENCIAS.md](COMPILACION_SIN_ADVERTENCIAS.md) |

## Contratos y formatos (consultar antes de tocar el módulo)

- Mecánicas de cada juego (topes, experiencia, objetos infinitos, compra única, enfermera, equipos…), su código y sus límites: [MECANICAS_POR_JUEGO.md](MECANICAS_POR_JUEGO.md).
- Megaevoluciones y habilidades en USUM (diagnóstico, investigación abierta): [MEGAS_HABILIDADES_USUM_DIAGNOSTICO.md](MEGAS_HABILIDADES_USUM_DIAGNOSTICO.md).
- Mega Ability Sync en X/Y (experimental, sin prueba en juego): [MEGA_ABILITY_SYNC_GEN6_XY.md](MEGA_ABILITY_SYNC_GEN6_XY.md).
- Mega Ability Sync en USUM (habilidad de las megaevoluciones entre dos juegos; confirmado en un combate real el 13/11/2026 con el parche en los dos): [MEGA_ABILITY_SYNC_USUM.md](MEGA_ABILITY_SYNC_USUM.md).
- Compatibilidad con mods (Pokémon USUM Expansion y Boundless Black 2; beta, pendiente de prueba en juego): [COMPATIBILIDAD_CON_MODS.md](COMPATIBILIDAD_CON_MODS.md).
- Capacidades de parches (informe de solo lectura): [CAPACIDADES_DE_PARCHES.md](CAPACIDADES_DE_PARCHES.md).
- Caramelos Raros personalizados en Rubí Omega (usar varios a la vez desde la Bolsa; confirmado en juego por el propietario): [CARAMELOS_RAROS_PERSONALIZADOS_OR.md](CARAMELOS_RAROS_PERSONALIZADOS_OR.md).
- Caramelos Raros personalizados en Ultra Sol y Ultra Luna (`Bag.cro`, ventana de cantidad de la tienda, compatible con las mentas; prototipo confirmado en juego): [CARAMELOS_RAROS_PERSONALIZADOS_USUM.md](CARAMELOS_RAROS_PERSONALIZADOS_USUM.md).
- Habilidades especiales · Multitipo en otras especies (Ultra Sol/Ultra Luna, experimental, sin prueba jugable): [MULTITIPO_OTRAS_ESPECIES_USUM.md](MULTITIPO_OTRAS_ESPECIES_USUM.md).
- Habilidades especiales · Disfraz en otras especies (Ultra Sol/Ultra Luna, experimental; confirmado en juego): [DISFRAZ_OTRAS_ESPECIES_USUM.md](DISFRAZ_OTRAS_ESPECIES_USUM.md).
- Habilidades especiales · Sistema Alfa en otras especies (Ultra Sol/Ultra Luna, experimental, combinable con Multitipo; confirmado en juego): [SISTEMA_ALFA_OTRAS_ESPECIES_USUM.md](SISTEMA_ALFA_OTRAS_ESPECIES_USUM.md).
- Perfiles compartibles (juegos 3DS): [PERFILES_COMPARTIBLES.md](PERFILES_COMPARTIBLES.md) y su contrato [SHAREABLE_PROFILE_V1.md](../contracts/SHAREABLE_PROFILE_V1.md).
- Profile V2 (perfil unificado: modelo, semillas, integridad, registro de tipos; solo infraestructura): [PROFILE_V2.md](../contracts/PROFILE_V2.md).
- Perfiles de Nintendo DS (operaciones `nds.*`): [NDS_PROFILE_V2.md](../contracts/NDS_PROFILE_V2.md).
- [Análisis de una ROM ya hecha (3DS, Espada/Escudo y DS)](ANALISIS_ROM.md): comparación con el juego limpio y creación de un perfil fiel o de la misma estructura.
- Catálogo de perfiles oficiales (manifiesto, huellas, selección por familia y título, complementos y variantes): [OFFICIAL_CATALOG.md](../contracts/OFFICIAL_CATALOG.md).
- Gestor de perfiles (sección Perfiles: biblioteca, importación, edición, semillas, plan y aplicación con el runner): [GESTOR_PERFILES.md](GESTOR_PERFILES.md).
- Batch desde un perfil (varias ROMs con el runner, semillas por ROM, informe del lote y repetición): [BATCH_PERFILES.md](BATCH_PERFILES.md).
- Guía de niveles (`level-caps.txt` al aplicar un perfil, junto a cada ROM del Batch o exportada a mano): [GUIA_NIVELES.md](GUIA_NIVELES.md).
- Historial portable (templates CSV de evoluciones y movimientos en Global Template y perfiles, sin los archivos originales): [HISTORIAL_PORTABLE_TEMPLATES.md](HISTORIAL_PORTABLE_TEMPLATES.md).
- Extensión V3 del historial (archivo paralelo subordinado al diario: identidad de operaciones, semillas registradas, persistencia, deshacer/rehacer y exportación): [HISTORIAL_EXTENSION_V3.md](HISTORIAL_EXTENSION_V3.md).
- Matriz de captura del historial por familia y módulo: [HISTORIAL_V3_MATRIZ.md](HISTORIAL_V3_MATRIZ.md).
- Semillas `dr-seed-1` (semilla maestra UInt64, derivación por ROM, operación y flujo, `RngScope` y semillas heredadas): [SEMILLAS_DR_SEED_1.md](SEMILLAS_DR_SEED_1.md).
- Global Template y Batch 3DS: [HITO_16_GLOBAL_TEMPLATE_BATCH.md](HITO_16_GLOBAL_TEMPLATE_BATCH.md), [GLOBAL_TEMPLATE_APLICACION_20261020.md](GLOBAL_TEMPLATE_APLICACION_20261020.md), [MODIFICACIONES_MANUALES_GLOBAL.md](MODIFICACIONES_MANUALES_GLOBAL.md)
- Creador de templates: [CREADOR_TEMPLATES.md](CREADOR_TEMPLATES.md), [ITERACION_74_PLANTILLAS_VALIDACION.md](ITERACION_74_PLANTILLAS_VALIDACION.md)
- Compatibilidad de formatos antiguos y hashes de assets: [ITERACION_83_DEFINITIVO_COMPATIBLE.md](ITERACION_83_DEFINITIVO_COMPATIBLE.md)
- Rendimiento de Batch, rebuild y cachés: [ITERACION_84_RENDIMIENTO_BATCH.md](ITERACION_84_RENDIMIENTO_BATCH.md), [OPTIMIZACION_LECTURA_REBUILD.md](OPTIMIZACION_LECTURA_REBUILD.md), [REBUILD_TIENDAS_RENDIMIENTO.md](REBUILD_TIENDAS_RENDIMIENTO.md), [HISTORIAL_VERIFICADO_REBUILD.md](HISTORIAL_VERIFICADO_REBUILD.md)
- Volver a extraer y editar ROM ya reconstruidas (.3ds y .cxi): [REEXTRACCION_3DS_CXI.md](REEXTRACCION_3DS_CXI.md)
- Encuentros Gen7 (miembros comprimidos) y bloqueo de interacción: [ITERACION_86_ENCUENTROS_BLOQUEO.md](ITERACION_86_ENCUENTROS_BLOQUEO.md)
- Textos: [TEXTOS_CLASIFICACION.md](TEXTOS_CLASIFICACION.md), [ETIQUETAS_TEXTOS.md](ETIQUETAS_TEXTOS.md), [VARIABLES_COMANDOS_TEXTOS.md](VARIABLES_COMANDOS_TEXTOS.md)
- Paridad de acciones (datos): [PARIDAD_ACCIONES.csv](PARIDAD_ACCIONES.csv), [PARIDAD_CONSOLIDADA_71.csv](PARIDAD_CONSOLIDADA_71.csv)

## 3DS: funciones específicas

- Compras únicas en tiendas especiales (USUM): [COMPRAS_UNICAS_TIENDAS_ESPECIALES.md](COMPRAS_UNICAS_TIENDAS_ESPECIALES.md), [PENDIENTE_COMPRAS_UNICAS_USUM.md](PENDIENTE_COMPRAS_UNICAS_USUM.md)
- Gen7: obediencia de intercambios, formas Mega obtenibles, pista del Ultraviaje y lista blanca de compra única: [GEN7_OBEDIENCIA_MEGAS_ULTRAVIAJE_LISTA_BLANCA.md](GEN7_OBEDIENCIA_MEGAS_ULTRAVIAJE_LISTA_BLANCA.md)
- Cuelgue en las pruebas de los pétalos (USUM): análisis de la ROM y corrección del recordador en consola: [ANALISIS_CRASH_PRUEBAS_PETALOS.md](ANALISIS_CRASH_PRUEBAS_PETALOS.md)
- Auditoría de permisos de memoria del código ARM inyectado (USUM): [AUDITORIA_MEMORIA_ARM.md](AUDITORIA_MEMORIA_ARM.md)
- Pickup (LZ11): [CORRECCION_PICKUP_LZ11.md](CORRECCION_PICKUP_LZ11.md)
- Asistente y vista guiada: [INICIO_MODOS_ASISTENTE.md](INICIO_MODOS_ASISTENTE.md), [AJUSTES_ASISTENTE_VISTA_GUIADA.md](AJUSTES_ASISTENTE_VISTA_GUIADA.md)
- Sprites remotos: [SPRITES_REMOTOS_OPCIONALES.md](SPRITES_REMOTOS_OPCIONALES.md)
- Wild: [WILD_CIERRE_INTEGRAL_LOCAL.md](WILD_CIERRE_INTEGRAL_LOCAL.md)

## Nintendo DS (Gen4 y Gen5)

- Fase 0, contenedor `.nds`, NARC e identidad: [NDS_FASE0_CONTENEDOR.md](NDS_FASE0_CONTENEDOR.md)
- Fase 1, lectura de datos Gen5 (Negro y Blanco ES): [NDS_FASE1_GEN5_LECTURA.md](NDS_FASE1_GEN5_LECTURA.md)
- Fase 2a, randomizer Gen5 de entrenadores y encuentros: [NDS_FASE2A_GEN5_RANDOMIZER.md](NDS_FASE2A_GEN5_RANDOMIZER.md)
- Fase 2b, randomizer DS en la aplicación: [NDS_FASE2B_GEN5_INTERFAZ.md](NDS_FASE2B_GEN5_INTERFAZ.md)
- Fase 3, overlays e iniciales Gen5: [NDS_FASE3_GEN5_INICIALES.md](NDS_FASE3_GEN5_INICIALES.md)
- Fase 4, objetos del mapa y tiendas Gen5: [NDS_FASE4_GEN5_OBJETOS.md](NDS_FASE4_GEN5_OBJETOS.md)
- Fase 5, Blanco 2 (USA/EUR): [NDS_FASE5_BLANCO2.md](NDS_FASE5_BLANCO2.md)
- Fase 6, Gen4 (Diamante, Platino y HeartGold): entrenadores y encuentros: [NDS_FASE6_GEN4.md](NDS_FASE6_GEN4.md)
- Fase 7a, ARM9, objetos del mapa y tiendas de Gen4: [NDS_FASE7A_GEN4_OBJETOS.md](NDS_FASE7A_GEN4_OBJETOS.md)
- Fase 7b, iniciales de Gen4: [NDS_FASE7B_GEN4_INICIALES.md](NDS_FASE7B_GEN4_INICIALES.md)
- Fase 8, perfil de romhacks: [NDS_FASE8_ROMHACKS.md](NDS_FASE8_ROMHACKS.md)
- Fase 9, DS integrado en la interfaz principal (espacio de trabajo y vista compartida): [NDS_FASE9_INTEGRACION.md](NDS_FASE9_INTEGRACION.md)
- Fase 10, datos de Pokémon, movimientos, Level Up, evoluciones y MT/MO con randomización al estilo UPR-ZX: [NDS_FASE10_DATOS.md](NDS_FASE10_DATOS.md)
- Fase 11, más herramientas de UPR-ZX (entrenadores, salvajes, estáticos, intercambios) y ajustes del juego de Gen4: [NDS_FASE11_UPR_AJUSTES.md](NDS_FASE11_UPR_AJUSTES.md)
- Fase 12, Global Template y Batch ROM Builder para DS: [NDS_FASE12_GLOBAL_BATCH.md](NDS_FASE12_GLOBAL_BATCH.md)
- Fase 13, reglas de entrenador (equipos, movimientos, objetos, IV, IA), combates dobles y tabla BST editable: [NDS_FASE13_ENTRENADORES_BST.md](NDS_FASE13_ENTRENADORES_BST.md)
- Fase 14, movimientos huevo, tutores, lista de MT de Gen4, objeto del inicial, nombres de entrenador y más ajustes (tabla de tipos, captura, Recogida, Gen5): [NDS_FASE14_TUTORES_HUEVO_AJUSTES.md](NDS_FASE14_TUTORES_HUEVO_AJUSTES.md)

## Diamante Brillante y Perla Reluciente (Switch)

[SWITCH_DIAMANTE_BRILLANTE_PERLA_RELUCIENTE.md](SWITCH_DIAMANTE_BRILLANTE_PERLA_RELUCIENTE.md): requisitos, edición, perfiles, límites y lista de pruebas en el juego.

## Espada/Escudo (Switch)

MT del suelo, SWSH-002-MT: [SWITCH_MT_CAMPO.md](SWITCH_MT_CAMPO.md).

Orden cronológico aproximado, del más antiguo al más reciente:

1. [VIABILIDAD_SWITCH.md](VIABILIDAD_SWITCH.md)
2. [SWITCH_SWSH_PROTOTIPO.md](SWITCH_SWSH_PROTOTIPO.md), [SWITCH_SWSH_RANDOMIZACION.md](SWITCH_SWSH_RANDOMIZACION.md)
3. [SWITCH_SWSH_PRIORIDADES.md](SWITCH_SWSH_PRIORIDADES.md), [SWITCH_ESPADA_CORRECCIONES.md](SWITCH_ESPADA_CORRECCIONES.md)
4. Combate sorpresa (prototipo propio, ahora investigación): [SWITCH_ESPADA_COMBATE_SORPRESA.md](SWITCH_ESPADA_COMBATE_SORPRESA.md), [SWITCH_ESPADA_COMBATE_SORPRESA_INTEGRACION.md](SWITCH_ESPADA_COMBATE_SORPRESA_INTEGRACION.md)
5. Runtime PokeFeur: [SWITCH_POKEFEUR_PRUEBA.md](SWITCH_POKEFEUR_PRUEBA.md), [POKEFEUR_RUNTIME_INTEGRACION.md](POKEFEUR_RUNTIME_INTEGRACION.md)
6. [SWITCH_PKNX_INTEGRACION_Y_SEMILLAS.md](SWITCH_PKNX_INTEGRACION_Y_SEMILLAS.md), [SWITCH_CORRECCION_VISUAL.md](SWITCH_CORRECCION_VISUAL.md)
7. [SWITCH_PARIDAD_CON_3DS.md](SWITCH_PARIDAD_CON_3DS.md), [SWITCH_TABLAS_Y_ENTRENADORES_IMPORTANTES.md](SWITCH_TABLAS_Y_ENTRENADORES_IMPORTANTES.md)
8. [SWITCH_GLOBAL_BATCH_Y_AJUSTES.md](SWITCH_GLOBAL_BATCH_Y_AJUSTES.md), [SWITCH_DIVINESWORD_CAPS_Y_ALCANCES.md](SWITCH_DIVINESWORD_CAPS_Y_ALCANCES.md)
9. [SWITCH_MOVIMIENTOS_EVOLUCIONES_HISTORIAL.md](SWITCH_MOVIMIENTOS_EVOLUCIONES_HISTORIAL.md), [RETIRADA_TEMPORAL_ANIMACIONES_POKEDEX.md](RETIRADA_TEMPORAL_ANIMACIONES_POKEDEX.md)
10. [SWITCH_ESCUDO_VALIDACION_Y_COMBATES_DOBLES.md](SWITCH_ESCUDO_VALIDACION_Y_COMBATES_DOBLES.md) (más reciente)

Licencias de terceros: [`docs/third-party/`](../third-party/).

## Releases

- Candidato prerelease pendiente de autorización: [0.14.0 Preview 4](RELEASE_0.14.0_PREVIEW_4.md).

- Previews WPF: [PREVIEW_1](RELEASE_0.8.0_PREVIEW_1.md), [PREVIEW_2](RELEASE_0.8.0_PREVIEW_2.md), [PREVIEW_3](RELEASE_0.8.0_PREVIEW_3.md), [PREVIEW_4](RELEASE_0.8.0_PREVIEW_4.md), [0.9.0 PREVIEW_1](RELEASE_0.9.0_PREVIEW_1.md), [0.10.0 PREVIEW_1](RELEASE_0.10.0_PREVIEW_1.md), [0.11.0 PREVIEW_1](RELEASE_0.11.0_PREVIEW_1.md), [0.12.0 PREVIEW_1](RELEASE_0.12.0_PREVIEW_1.md), [0.13.0 PREVIEW_1](RELEASE_0.13.0_PREVIEW_1.md), [0.14.0 PREVIEW_1](RELEASE_0.14.0_PREVIEW_1.md)
- Línea estable WinForms: `release_notes_v4.*_es.md` en la raíz del repositorio.

## Historial de desarrollo 3DS (registros cronológicos)

Registros de entregas pasadas. Útiles para entender por qué existe un comportamiento, no para conocer el estado actual.

- Hitos 01–20: `HITO_01.md` … `HITO_20_PARIDAD_VIVA_Y_WILD_V1.md` (el hito 19 no tiene documento propio).
- Iteraciones 21–61: `ITERACION_21_GEN6_LOCAL.md` … `ITERACION_61_MT_TUTORES_TIENDAS_GLOBAL_BATCH_LOCAL.md`, con `ITERACIONES_62_63_TEXTOS_WILD_PICKUP_LOCAL.md` y `ITERACIONES_64_70_CIERRE_MODULOS_Y_SUN_LOCAL.md`.
- Candidato 71: [ESTADO_CANDIDATO_71.md](ESTADO_CANDIDATO_71.md). Las iteraciones 72–73 no tienen archivo propio.
- Iteraciones 74–86: `ITERACION_74_PLANTILLAS_VALIDACION.md` … `ITERACION_86_ENCUENTROS_BLOQUEO.md` (la 85 no tiene documento propio).
- Primera parte visual: [HITO_01_1_VISUAL.md](HITO_01_1_VISUAL.md).

## Candidata privada

- [1.0.0-rc.1: preparación y alcance del paquete privado](RELEASE_1.0.0_rc.1.md)

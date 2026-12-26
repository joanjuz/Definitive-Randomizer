# Definitive Randomizer v1.1.0-preview.11 — acceso anticipado

@DISTRIBUTION_STATUS@

Versión del paquete: **1.1.0-preview.11**. Commit exacto compilado: `@BUILD_COMMIT@`. `VERSION.txt` y `BUILD_PROVENANCE.json` identifican la misma compilación.

@DISTRIBUTION_METADATA@

Versión de **acceso anticipado**. Incluye todo lo de la [1.1.0-preview.10](RELEASE_1.1.0_PREVIEW_10.md) y, por tanto, lo de las versiones anteriores y de la estable 1.0.0. Si buscas la versión más probada, usa la 1.0.0 ([LINEAS_DE_VERSION.md](LINEAS_DE_VERSION.md)).

## Novedades de la preview.11

Compatibilidad con dos mods, en **beta**. Se ha comprobado con los archivos reales de cada mod y se ha probado en el juego con Ultrasol Expansion y Boundless Black 2 randomizados. El detalle, los pasos y la lista de pruebas están en [COMPATIBILIDAD_CON_MODS.md](COMPATIBILIDAD_CON_MODS.md).

### Pokémon USUM Expansion

- El programa reconoce Ultrasol y Ultraluna ampliados: 1025 especies, formas y Megas nuevas, 920 movimientos, objetos y habilidades.
- Los randomizadores usan las generaciones 8 y 9, y no reparten habilidades que solo sirven a su propia especie.
- Funcionan tus perfiles, los perfiles oficiales y el Batch por perfil.
- Se pueden instalar los topes de nivel, los objetos persistentes, Shiny Rate, las mentas, Caramelos Raros con cantidad, Multitipo, Sistema Alfa, Disfraz, Mega Ability Sync, el recordador de movimientos, los intercambios que aceptan cualquier Pokémon y los once efectos de combate.
- El análisis de ROM compara tu juego con el mismo mod sin randomizar.

### Boundless Black 2 (español, 1.0.9)

- Se abre como un juego más de Nintendo DS, con sus 1025 especies y el tipo Hada.
- Se pueden randomizar los salvajes, los entrenadores, los iniciales, los combates fijos, los regalos, los datos de Pokémon, las evoluciones, los intercambios, los objetos, los tutores, los combates dobles y las tiendas, también las que añade el hack.
- Ajustes: correr sin Deportivas, captura garantizada, sin música de PS bajos, eclosión rápida y otros.
- Funcionan tus perfiles, los diez perfiles oficiales, el Batch y el análisis de ROM.
- Superguarda prohibida no aparece: el hack exige una marca para leer las habilidades nuevas, y el programa la escribe.
- «Permitir MO», la compatibilidad de MT por tipo y los objetos aleatorios usan los datos del hack; ya no salen objetos «???».

### Perla, SoulSilver y Negro 2

- Se abren como los demás juegos de Nintendo DS, con las mismas opciones que Diamante, HeartGold y Blanco 2: randomizadores, ajustes, editor de mapas, tus perfiles, los diez perfiles oficiales, Batch y análisis de ROM.
- Versiones admitidas: **Perla Europa rev. 13** (`APAE`), **SoulSilver España** (`IPGS`) y **Negro 2 España** (`IRES`). Otras regiones se rechazan.
- Comprobado con las ROM reales por análisis de archivos y probado en el juego con una ROM randomizada de cada uno.

- Corregido: «Caramelo Raro barato» deshacía en HeartGold y SoulSilver los iniciales, los objetos ocultos y las tiendas ya cambiados, y en los demás juegos de DS, las tiendas. Ajustar niveles en una operación aparte también partía de los datos originales.

### Diamante Brillante y Perla Reluciente (Switch)

- Se abre la carpeta extraída del juego con la actualización **1.3.0** y se exporta un mod para Ryujinx o Atmosphère. La extracción no se modifica.
- Se trabaja como en los juegos de Nintendo DS: cada sección se edita a mano o se randomiza con vista previa, los cambios se guardan solos y se pueden deshacer.
- Incluye tus perfiles, ocho perfiles oficiales, Global Template, Batch y la creación de un perfil desde un mod ya hecho.
- El maletín muestra los iniciales nuevos, con su nombre en todos los idiomas. Mesprit y Cresselia también se pueden cambiar.
- Comprobado con los archivos reales y probado en Ryujinx con un mod randomizado de cada juego. Detalle: [SWITCH_DIAMANTE_BRILLANTE_PERLA_RELUCIENTE.md](SWITCH_DIAMANTE_BRILLANTE_PERLA_RELUCIENTE.md).

### Perfiles de Pokémon X y Pokémon Y

- Un perfil creado en un proyecto se puede aplicar en el de otra persona, en X o en Y: las zonas de captura, los topes de nivel, las mentas y sus iconos, Persistent Items, Mega Ability Sync y las tiendas con artículos añadidos ya no exigen los mismos bytes que tenía su autor.
- «Reconstruir hashes CRO y CRR» funciona en cualquier proyecto, también en perfiles creados con versiones anteriores.
- Las mentas de X/Y y sus iconos se pueden instalar desde un perfil. Si faltan las imágenes de los iconos, el plan ofrece descargarlas.
- Nuevo **Mega Ability Sync para X/Y** (experimental, sin prueba en juego): [MEGA_ABILITY_SYNC_GEN6_XY.md](MEGA_ABILITY_SYNC_GEN6_XY.md).

### Precios de objetos en los perfiles (juegos de 3DS)

- «Aplicar economía» y el multiplicador de precios de Objetos ya se guardan al crear un perfil desde el historial, con el precio exacto de cada objeto.
- En un historial anterior a esta versión solo consta el preset: el perfil usa sus precios. Si cambiaste alguno a mano, revísalo.
- En Perfiles → «Aplicar», un botón lleva a «Semillas», donde está «Nuevas semillas, mismas reglas…».

### Cambios visibles y zonas de captura

- Al aplicar un perfil, cada sección de la barra lateral muestra su número de cambios, igual que con los cambios manuales. También en los proyectos donde ya habías aplicado uno.
- En Movimientos, un botón y una tarjeta destacada enseñan el efecto especial de Escudo Real: si baja 1 o 2 niveles de Ataque, y permiten cambiarlo.
- En el editor de mapas de X/Y, una zona de captura puede tener una tabla de encuentros nueva, con los niveles que elijas, sin copiar otra zona.

### Correcciones en los randomizadores (juegos sin mods)

- **Entrenadores, objetos:** «Excluir objetos poco útiles» ya no deja Balls, medicinas, piedras evolutivas, fósiles ni objetos que solo sirven a otra especie. En Smart Items, «Fuerte» reparte más variedad.
- **Entrenadores, Megas (Gen 7):** «Asegurar Megaevoluciones del postgame» ya se puede desactivar. Viene activada, como hasta ahora. En 3DS, la última Mega de la lista también puede salir.
- **Entrenadores, reglas individuales (3DS):** también funcionan en entrenadores corrientes, sin cambiar el nivel de los demás.
- **Entrenadores, movimientos (3DS):** el mínimo de STAB usa los tipos de la forma regional.
- **Tiendas (3DS):** al randomizar no salen objetos sin precio, como Master Ball gratis, ni se repite un producto en la misma tienda. Una lista elegida a mano se respeta.
- **Evoluciones (3DS):** una especie ya no puede evolucionar a sí misma, y «Compartir tipo con especie previa» compara con el Pokémon que evoluciona.
- **Negro/Blanco y Negro 2/Blanco 2:** ya no salen objetos «???».

## Riesgos y limitaciones

- El programa no incluye los mods. En la Expansion hay que añadir aparte el archivo de modelos.
- **Expansion:** antes del primer cambio, usa «Integridad CRO/CRR» y reconstruye. No funcionan el Batch clásico, los Global Template ni la exportación al Tracker.
- **Boundless:** no se pueden cambiar la tabla de tipos ni la lista de MT, y los niveles de los perfiles oficiales no se han medido en este juego. No se han probado la 1.1.0 ni la edición inglesa.
- Un perfil de X/Y con estas operaciones no se puede aplicar en la preview.10 ni en anteriores.
- **Semillas:** en los juegos de 3DS, y en Negro/Blanco y Negro 2/Blanco 2, la misma semilla o el mismo perfil puede dar otro resultado que en la preview.10 en entrenadores, objetos, tiendas y evoluciones, por las correcciones de arriba. Lo ya randomizado no cambia.
- Los perfiles oficiales de DS, Espada y Escudo de esta versión no funcionan en la preview.10 ni en anteriores.
- Siguen vigentes las limitaciones de la preview.10 que no se mencionan aquí. Consulta también [LIMITACIONES_ESTABLE.md](LIMITACIONES_ESTABLE.md).
- Trabaja siempre con copias y respalda tus partidas.

@DISTRIBUTION_WORKFLOW@

# Mecánicas de Diamante, Platino y HeartGold con código propio

- `mechanics.s`: bloque Thumb (experiencia, tope de nivel, shiny, objetos persistentes y objetos de uso infinito).
- `generate.py [--check]`: lo ensambla para cada juego y escribe `pk3DS.Core/NDS/Gen4CodePayload.cs` (keystone-engine 0.9.2).
- `verify.py <carpeta> <Diamante> <Platino> <HeartGold>`: arranca en Unicorn las copias creadas por
  `3DS.Progressive.Tests --nds-own-code-real` y comprueba cada enganche. Las funciones del juego se sustituyen; no equivale a una prueba en juego.

El bloque va en la primera sección que el propio juego carga (ITCM, 0x01FF8800). El ARM9 crece y, al guardar la ROM, la tabla de overlays y los
overlays que estorben pasan al espacio libre. Las direcciones, medidas en cada ejecutable, están en `Gen4Code.cs`; Perla y SoulSilver no están medidas.

El bloque incluye también la compra única, los equipos de los jefes y los objetos que abren el recordador, el mote y la menta. La quinta generación usa `../gen5-*`.

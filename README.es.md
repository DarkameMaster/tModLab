# tModLab

Pruebas automáticas para mods de tModLoader **en el juego real**, pensadas para que una IA (o un script, o tú) compruebe por sí sola si un mod funciona.

[English](README.md) · [Guía para IAs](AGENTS.md) · [Referencia](docs/REFERENCE.md)

## Qué hace

- **Una sola orden**: compila una copia de tu mod, abre un tModLoader aparte, crea un personaje y un mundo de prueba, juega el escenario y da un veredicto.
- **No toca tu juego**: carpeta de guardado propia, sin sonido y sin ventana: el juego corre en un escritorio oculto de Windows, así que nada parpadea ni te quita el foco o el ratón. Con `--show` se ve.
- **`smoke`**: prueba todos los objetos, NPC, bloques, paredes y efectos de cualquier mod sin escribir nada. Si uno congela o cierra el juego, dice cuál y sigue con el resto.
- **Escenarios en JSON**: 35 operaciones (usar un objeto, crear enemigos, fabricar, pulsar la tecla de un mod, guardar y volver a entrar…) y sondas que leen cualquier dato del juego o del mod.
- **Multijugador**: con `"players": 2` el escenario corre con un servidor dedicado de verdad y un juego oculto por jugador, todo en tu PC. Cada paso dice quién lo hace, y a cualquier juego se le puede preguntar qué sabe de los demás: lo que tu mod se olvida de sincronizar sale a la luz.
- **Ve las excepciones que Terraria esconde**, con archivo y línea.
- **Veredictos honestos**: PASS, FAIL o INCONCLUSIVE. Una prueba que no comprobó nada nunca es un PASS.
- **Modo en vivo**: el juego queda abierto y congelado mientras le mandas pasos.

## Qué hace falta

Windows, Terraria y tModLoader de Steam (con Steam abierto) y el SDK de .NET 8, el mismo que se usa para hacer mods.

## Empezar

```
git clone https://github.com/DarkameMaster/tModLab
cd tModLab
tmodlab doctor
tmodlab run examples/scenarios/sample --mod examples/SampleMod
tmodlab run examples/scenarios/sample-multiplayer --mod examples/SampleMod
tmodlab smoke --mod "C:\ruta\a\TuMod"
```

Para una IA: «Lee AGENTS.md en la carpeta de tModLab y prueba mi mod con él».

## Límites

- Solo probado en Windows con la versión de Steam.
- El multijugador (de 2 a 4) corre en un solo PC: no prueba el retraso ni los paquetes perdidos.
- No juzga gráficos, sonido ni equilibrio: hace capturas, y alguien tiene que mirarlas.
- `smoke` encuentra excepciones, cuelgues y cierres, no comportamientos equivocados: para eso se escribe un escenario.
- Separa las partidas, pero no es una caja de seguridad: no pruebes mods en los que no confíes.

Sin relación con Re-Logic ni con el equipo de tModLoader. Licencia MIT.

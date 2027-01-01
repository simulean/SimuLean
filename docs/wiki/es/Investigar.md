En inglés: [Research](https://github.com/simulean/SimuLean/wiki/Research)

Lo que necesitas para usar SimuLean en un estudio que otras personas puedan comprobar. Haz antes [tu primera hora](https://github.com/simulean/SimuLean/wiki/Tu-primera-hora). Los documentos a los que lleva esta página están en inglés.

## Resultados que se pueden repetir

- **Fija la semilla**: en el Simulation Clock (el reloj del modelo), *Seed Mode* = *Fixed*. El mismo modelo, con la misma semilla y los mismos ajustes, da los mismos números. Cada elemento tiene sus propios números aleatorios, ligados a su nombre: añadir un elemento no cambia los de los demás, pero si le cambias el nombre a uno, cambian los suyos.
- **Indica la versión**, y no la cambies hasta que termine el estudio: con otra, la misma semilla puede dar otros números ([Versiones](https://github.com/simulean/SimuLean/wiki/Versiones)).
- **Compara con los mismos números aleatorios.** Los experimentos lo hacen por ti: la réplica 1 de todos los escenarios usa la misma semilla, y así las demás.
- **Indica el intervalo, el periodo de calentamiento y la duración**, no solo la media. Los resultados guardados conservan estos ajustes junto con los números ([resultados y datos](https://github.com/simulean/SimuLean/blob/main/docs/guide/results-and-data.md#reproducing-a-result)).
- **Publica el modelo** en [un solo fichero](https://github.com/simulean/SimuLean/wiki/Enviar-un-modelo), con su escena, sus datos y su ficha, y **tus resultados al lado**: el fichero no los lleva. En la ficha, escribe lo que has dado por supuesto.

Para comprobar tú el motor de simulación, empieza por el tutorial *Simulation against Theory* y por [sus cifras](https://github.com/simulean/SimuLean/blob/main/docs/guide/validation.md). Las [pruebas automáticas](https://github.com/simulean/SimuLean/blob/main/StandaloneTests/README.md) se ejecutan sin Unity.

## Desde Python

En la pestaña *Experiments*, **Export for Python…** escribe el modelo, el módulo que lo ejecuta y un programa de ejemplo que ya funciona. A partir de ahí, tu programa da valores a los parámetros y lee los resultados, muchos a la vez, con SciPy, Optuna o lo que uses.
Para ejecutarlo no hacen falta ni Unity ni ningún paquete de Python. Mira [SimuLean desde Python](https://github.com/simulean/SimuLean/blob/main/Tools/Python/README.md).

## Tus propios métodos

| Quieres | Usa |
|---|---|
| Buscar con uno de los siete algoritmos incluidos, o compararlos en tu problema | el [Optimizer](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Headless_And_Experiments.md#optimizer), con *Compare with…* |
| Probar un algoritmo de optimización tuyo | [Python](https://github.com/simulean/SimuLean/blob/main/Tools/Python/README.md#optimising), o una clase de C# [añadida al Optimizer](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Headless_And_Experiments.md#adding-things) |
| Decidir, durante la ejecución, qué vehículo o qué persona hace cada cosa | un [planificador](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Planners.md), en Python o en cualquier otro lenguaje. Se compara con las reglas habituales en el mismo modelo |
| Cambiar una decisión de un elemento | una [expresión](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Expressions.md) y, solo si no basta, una [regla de elección](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Choice_Rules.md) en C# |
| Añadir un tipo de elemento nuevo | C#, en el motor y en Unity. Empieza por [CONTRIBUTING](https://github.com/simulean/SimuLean/blob/main/CONTRIBUTING.md) y [la arquitectura](https://github.com/simulean/SimuLean/blob/main/docs/architecture.md) |
| Ejecutar modelos desde C#, sin Unity | [el motor por sí solo](https://github.com/simulean/SimuLean#from-c-without-unity) |
| Estudiar cómo construyen modelos los agentes de IA | [Hacer un modelo con una IA](https://github.com/simulean/SimuLean/wiki/Hacer-un-modelo-con-una-IA), y [la interfaz para agentes](https://github.com/simulean/SimuLean/blob/main/AGENTS.md) |

Compara tu método con una regla sencilla, no solo con no hacer nada. Una buena regla sencilla suele ser difícil de superar.

## Para citar SimuLean

- **El programa**: el DOI [10.5281/zenodo.24460337](https://doi.org/10.5281/zenodo.24460337) representa a todas las versiones. En Zenodo, toma el DOI de la versión que has usado. *Cite this repository*, en GitHub, da la referencia, a partir de [CITATION.cff](https://github.com/simulean/SimuLean/blob/main/CITATION.cff).
- **El artículo**: J. Pernas-Álvarez y D. Crespo-Pereira, *Agentic discrete-event simulation for manufacturing system design: an open 3D simulator, a benchmark and an industrial case*, [arXiv:2611.10602](https://doi.org/10.48550/arXiv.2611.10602) (2026).

SimuLean tiene la licencia [GNU GPL v3](https://github.com/simulean/SimuLean/blob/main/LICENSE). Si distribuyes una versión modificada, tiene que llevar la misma licencia.

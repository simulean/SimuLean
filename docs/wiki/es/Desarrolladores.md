En inglés: [Developers](https://github.com/simulean/SimuLean/wiki/Developers)

SimuLean es abierto: puedes leer cómo funciona, manejarlo desde un programa tuyo, cambiarlo y hacer tu propia versión. Esta página dice dónde empieza cada cosa. Los documentos a los que lleva están en inglés.

**En esta página:** [Una IA con los comandos de SimuLean](#una-ia-con-los-comandos-de-simulean) · [Una IA con vía libre](#una-ia-con-vía-libre) · [Los comandos sin una IA](#los-comandos-sin-una-ia) · [Tu propio programa](#tu-propio-programa) · [Un elemento o un paquete nuevo](#un-elemento-o-un-paquete-nuevo) · [Tu propia versión](#tu-propia-versión) · [Contribuir](#contribuir)

## Una IA con los comandos de SimuLean

Es lo que queda listo con [Conectar una IA](https://github.com/simulean/SimuLean/wiki/Conectar-una-IA), y basta para construir modelos, ejecutarlos, estudiarlos y presentarlos.
El agente habla con Unity por **MCP**, una forma común de que los agentes usen otros programas, y recibe comandos que hablan del modelo: añadir un elemento, conectar, validar, ejecutar, comparar. Sus nombres empiezan por `simulean_`.

Es la forma precisa de trabajar. Cada comando comprueba lo que recibe y dice qué está mal, y un cambio en el modelo se puede deshacer. Lo que trabaja con ficheros, no: borrar un modelo, una distribución o unos resultados, importar y exportar.

- Lo primero que debe leer el agente: [AGENTS.md](https://github.com/simulean/SimuLean/blob/main/AGENTS.md), y [su forma de trabajar](https://github.com/simulean/SimuLean/blob/main/docs/agents/workflow.md).
- Todos los comandos con sus argumentos: [la referencia](https://github.com/simulean/SimuLean/blob/main/docs/agents/commands.md).

## Una IA con vía libre

Si quieres cambiar el propio SimuLean (un elemento nuevo, otro comportamiento del motor, una herramienta que echas en falta), puedes abrirle todo al agente: las herramientas de Unity y el código. La licencia lo permite, y es una buena manera de aprender cómo se hace un simulador.

**Prepara un sitio donde pueda romper cosas.**

1. Descarga SimuLean con git, no en el zip: `git clone https://github.com/simulean/SimuLean.git`. Con git ves cada cambio y puedes volver atrás.
2. Crea una rama para tu trabajo: `git switch -c my-version`.
3. Activa las pruebas, una sola vez. A partir de ahí se ejecutan antes de cada commit: `git config core.hooksPath .githooks`. Lo que necesitan está en [CONTRIBUTING](https://github.com/simulean/SimuLean/blob/main/CONTRIBUTING.md#set-up).
4. Guarda tus modelos en otra copia de SimuLean.

**Dale todas las herramientas de Unity.**

- *Claude Code.* En un terminal, en la carpeta del proyecto, con tu propia ruta:

  ```
  claude mcp add --scope local --transport stdio unity-editor-mcp unity mcp -- --tool-groups --project-path "C:\SimuLean"
  ```

  Es solo para ti y para esa carpeta, y sustituye a la lista corta que trae el proyecto. Claude avisa de que hay dos entradas con ese nombre: es normal. Para volver atrás: `claude mcp remove unity-editor-mcp -s local`.
- *Codex y los demás.* `unity mcp configure`, la orden de [Conectar una IA](https://github.com/simulean/SimuLean/wiki/Conectar-una-IA), ya les da todo.

**Dile para qué está ahí.** Si no dices nada, lee las instrucciones para construir modelos. Empieza con:

> Vamos a cambiar el propio SimuLean, no a construir un modelo. Lee CLAUDE.md y las partes de docs/architecture.md que vayas a tocar. Cuéntame tu plan antes de editar, y escribe una prueba para lo que añadas.

**En qué fijarse.**

- Ahora también tiene herramientas que ejecutan cualquier código, borran ficheros del proyecto y cierran Unity. Haz que pregunte antes de actuar, y lee lo que pregunta. Si lo dejas trabajar por su cuenta, haz antes un commit de lo tuyo.
- Lee el cambio antes de quedártelo: `git diff`. Que las pruebas pasen quiere decir que lo de antes sigue funcionando, no que lo nuevo esté bien.
- Con Claude Code, las pruebas también se pueden ejecutar después de cada edición. Las pocas líneas que lo activan están en [CONTRIBUTING](https://github.com/simulean/SimuLean/blob/main/CONTRIBUTING.md#tests).
- Si le das un modelo a otra persona, solo se abrirá bien si también tiene tu versión.

## Los comandos sin una IA

Los mismos comandos se pueden escribir en un terminal o llamar desde un script. Necesitas [la herramienta de línea de comandos de Unity](https://github.com/simulean/SimuLean/wiki/Conectar-una-IA#paso-a-conecta-unity-para-cualquier-agente) y SimuLean abierto en Unity. En la carpeta del proyecto:

```
unity command --query simulean
unity command simulean_types
```

La primera línea enumera los comandos y la segunda ejecuta uno. Escribe los argumentos con `=`, como en `unity command simulean_run_status --wait=50`: con un espacio, la herramienta de Unity puede tomarlos por suyos. También puede usarlos cualquier programa que hable MCP.

## Tu propio programa

| Quieres | Usa |
|---|---|
| Dar valores a un modelo y leer sus resultados, desde Python | pestaña *Experiments* ▸ **Export for Python…**, y [SimuLean desde Python](https://github.com/simulean/SimuLean/blob/main/Tools/Python/README.md) |
| Decidir, durante la ejecución, qué vehículo o qué persona hace cada cosa | un [planificador](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Planners.md), en Python o en cualquier otro lenguaje |
| Usar el motor en C#, sin Unity | [el motor por sí solo](https://github.com/simulean/SimuLean#from-c-without-unity) |
| Ejecutar muchos modelos sin ninguna ventana abierta | [el *runner*](https://github.com/simulean/SimuLean/blob/main/Tools/Runner/README.md) |

Para un estudio, mira también [Investigar](https://github.com/simulean/SimuLean/wiki/Investigar#tus-propios-métodos).

## Un elemento o un paquete nuevo

Busca primero una manera de hacerlo sin código. Muchas veces basta con una [expresión](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Expressions.md), una [reacción](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Signals_And_Reactions.md) o una [regla de elección](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Choice_Rules.md), que es una sola decisión en C# y no cambia SimuLean.

- **Un elemento** tiene dos mitades: una en el motor (`Assets/SimuLean.Net`), que no sabe nada de Unity, y otra en Unity (`Assets/SimuLean.Unity`), que lo dibuja y te deja ajustarlo. [La arquitectura](https://github.com/simulean/SimuLean/blob/main/docs/architecture.md) explica las dos, y qué pruebas tiene que pasar uno nuevo.
- **Un paquete** es una carpeta de `Assets/SimuLean.Packs` con los modelos 3D, los objetos ya preparados y los ejemplos de un sector. Toma como patrón uno que ya exista.

## Tu propia versión

Puedes cambiar SimuLean y usarlo como quieras, por tu cuenta o dentro de tu empresa, sin tener que enseñárselo a nadie.
Si das tu versión a otros, o un programa que contenga SimuLean, la [GNU GPL v3](https://github.com/simulean/SimuLean/blob/main/LICENSE) dice cómo: con la misma licencia y con el código fuente. Di qué has cambiado y conserva los nombres de los autores. Y [cítanos](https://github.com/simulean/SimuLean/wiki/Investigar#para-citar-simulean), por favor.

La manera más fácil de seguir el ritmo de las versiones nuevas es un *fork* en GitHub, con tus cambios en una rama.

## Contribuir

Si tu cambio puede servir a otros, nos gustaría tenerlo. Cuéntanoslo en el [foro](https://github.com/simulean/SimuLean/discussions) antes de empezar algo grande, y después lee [CONTRIBUTING](https://github.com/simulean/SimuLean/blob/main/CONTRIBUTING.md): las pruebas, las reglas del código y cómo enviarlo.
Necesitas el repositorio clonado con git: desde el zip de una versión no se pueden enviar cambios.

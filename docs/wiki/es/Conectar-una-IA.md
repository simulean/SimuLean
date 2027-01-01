En inglés: [Connect an AI](https://github.com/simulean/SimuLean/wiki/Connect-an-AI)

Conectada a SimuLean, una IA construye el modelo que le describes, lo ejecuta y te cuenta el resultado. Ves crecer el modelo en Unity.
En esta página la conectas, una sola vez. Después sigue con [Hacer un modelo con una IA](https://github.com/simulean/SimuLean/wiki/Hacer-un-modelo-con-una-IA), que importa más.

**En esta página:** [Lo que necesitas](#lo-que-necesitas) · [Paso A: Unity](#paso-a-conecta-unity-para-cualquier-agente) · [Paso B: Claude](#paso-b-con-claude) o [ChatGPT](#paso-b-con-chatgpt-codex) · [Paso C: ¿funciona?](#paso-c-comprueba-que-funciona) · [Lo que puedes aceptar](#lo-que-puedes-aceptar) · [Si no funciona](#si-no-funciona) · [Otros agentes](#otros-agentes-y-conectar-a-mano)

## Lo que necesitas

| | Por qué |
|---|---|
| SimuLean, [instalado](https://github.com/simulean/SimuLean/wiki/Instalar) y **abierto en Unity** | La IA trabaja en el Unity que tienes abierto. Si está cerrado, no puede hacer nada. |
| Un **agente de IA**: un programa en tu ordenador | Un chat en una página web solo puede hablar. Un agente puede además usar herramientas: aquí, las de SimuLean. Elige **Claude Code** o **Codex**, el agente de ChatGPT. |
| Una **cuenta** en esa empresa | Con ella inicias sesión en el agente. Mira en su página qué incluye. |
| **La herramienta de línea de comandos de Unity** | Es el cable entre el agente y Unity. En un Mac necesita macOS 14 o posterior. |

**Tus datos.** Lo que escribes, y lo que el agente lee en el proyecto, llega a esa empresa: si los datos son de una empresa o de un hospital, pide permiso antes, o cambia los nombres y las cifras.

Algunos pasos son órdenes para un **terminal**, una ventana en la que se dan instrucciones por escrito: *PowerShell* en el menú Inicio de Windows, *Terminal* en un Mac. Pega las líneas de una en una y pulsa Intro.
Cambia `C:\SimuLean` por la carpeta de tu proyecto, la que tiene `Assets` dentro. Conserva las comillas.

## Paso A. Conecta Unity (para cualquier agente)

1. Instala la herramienta de Unity. En Windows:

   ```
   winget install Unity.CLI
   ```

   En macOS o Linux: `curl -fsSL https://unity.com/install.sh | bash`. Hay más en [las instrucciones de Unity](https://docs.unity.com/en-us/unity-cli/use-unity-cli) (en inglés, como las demás guías de esta página).
2. **Cierra el terminal, abre otro** y compruébalo: `unity --version` responde con un número.
3. Con SimuLean abierto en Unity, escribe `unity status`. Deberías ver una línea con la carpeta de tu proyecto y la palabra **ready** (listo).

| Lo que ves | Qué hacer |
|---|---|
| No se reconoce `winget`, o está bloqueado | Usa la orden para PowerShell de las instrucciones de Unity, o pregunta a tu servicio de informática. |
| No se reconoce o no se encuentra `unity` | Abre otro terminal. Si sigue igual, reinicia el ordenador. |
| Tu proyecto no está en la lista | Ábrelo en Unity y espera a que termine de cargar. |
| Está, pero no pone *ready* | Mira Unity: está ocupado, o hay una ventana que espera una respuesta. |

Ahora elige uno de los dos: Claude o ChatGPT.

## Paso B, con Claude

La carpeta de SimuLean ya trae la conexión. Solo tienes que abrir la carpeta y aceptarla.

**En la aplicación de escritorio** (lo más fácil):

1. Instala [la aplicación de Claude](https://claude.com/download) e inicia sesión. La parte que necesitas es la pestaña **Code**, no el chat.
   Si ya la tenías abierta durante el paso A, ciérrala del todo y vuelve a abrirla: en Windows, busca su icono al lado del reloj.
2. Ahí, elige **Local** y tu carpeta de SimuLean, no la de encima ni una de dentro.
3. Puede preguntarte si confías en la carpeta y si aceptas el servidor `unity-editor-mcp`: di que sí.
4. Debajo del cuadro de mensajes, elige el modo **Manual**. Ve al [paso C](#paso-c-comprueba-que-funciona).

**En el terminal** (Claude Code):

1. Instálalo. En PowerShell: `irm https://claude.ai/install.ps1 | iex`. En macOS o Linux: `curl -fsSL https://claude.ai/install.sh | bash`. Después abre otro terminal.
2. Ve a la carpeta y arráncalo: `cd "C:\SimuLean"`, y luego `claude`. La primera vez abre el navegador para que inicies sesión.
3. Di que sí a la carpeta y al servidor `unity-editor-mcp`. Después escribe `/mcp`: tiene que aparecer como *connected* (conectado).
4. Pulsa Mayús+Tab hasta que el modo sea **Manual**. Ve al [paso C](#paso-c-comprueba-que-funciona).

Las guías de Anthropic: [aplicación de escritorio](https://code.claude.com/docs/en/desktop-quickstart), [terminal](https://code.claude.com/docs/en/quickstart).

## Paso B, con ChatGPT (Codex)

ChatGPT en el navegador no puede llegar a tu Unity. Codex sí: está en la aplicación de escritorio de ChatGPT, y también hay una versión para el terminal. Lo que hagas aquí vale para las dos.

1. Instala la aplicación de escritorio e inicia sesión ([guía de OpenAI](https://learn.chatgpt.com/docs/quickstart)). Para el terminal, mira [Codex CLI](https://learn.chatgpt.com/docs/codex/cli).
2. En el terminal:

   ```
   unity mcp configure codex --project-path "C:\SimuLean"
   ```

   Cambia también un ajuste de Codex, para que pueda hablar con Unity dentro de tu ordenador.
3. Cierra del todo la aplicación y vuelve a abrirla.
4. Elige **Codex**, no *ChatGPT*, y abre tu carpeta de SimuLean. En la versión de terminal: `cd "C:\SimuLean"`, y luego `codex`.
5. Escribe `/mcp`. Tiene que aparecer un servidor llamado `unity`.

## Paso C. Comprueba que funciona

Pega esto:

> Usa los comandos de SimuLean del servidor de Unity para crear un modelo nuevo llamado Hola, con un Source conectado a un Sink. No escribas código. Si no puedes llegar a Unity, dilo y para.

**Mira Unity, no la respuesta.** Si los dos objetos aparecen en la escena, está conectada. Un agente sin conexión también puede hablar de SimuLean con mucha soltura.

### Lo que puedes aceptar

Haz que el agente pregunte antes de actuar. En Claude, eso es el modo *Manual*. En *Auto* no pregunta, y una conversación nueva puede empezar en ese modo: míralo antes.

- **Claude** nombra un comando en cada pregunta. Di que sí a los que empiezan por `simulean_`, pero léelo antes si pone *delete*, *discard* o *remove* (borrar, descartar, quitar).
- **Codex y los demás** pueden nombrar un grupo, como `global_6`. Busca dentro qué comando es. Acepta una vez, no *always* (siempre): en los mismos grupos hay comandos que borran ficheros o cierran Unity.
- Di que no a `eval` y a `run_script`, que ejecutan cualquier código. `recompile` solo hace falta para una regla en C#.

### Si no funciona

| Lo que ocurre | Qué hacer |
|---|---|
| Dice que no tiene herramientas de Unity | Comprueba que Unity está abierto y que has abierto la carpeta correcta. Luego cierra del todo el agente y vuelve a abrirlo. Si la aplicación de Claude sigue sin tenerlas, [conéctala a mano](#otros-agentes-y-conectar-a-mano). |
| Dice que no hay ningún Unity, o ningún proyecto | Escribe `unity status`. La carpeta que muestra tiene que ser la del paso B. Si es otra, repite el paso B con la correcta. |
| Funcionaba y ha dejado de responder | Mira Unity: puede estar ocupado, o esperar una respuesta en una ventana. Después vuelve a pedírselo. |
| Empieza a escribir ficheros de C# o de Python | Dile: *«Constrúyelo con los comandos de SimuLean, en el Unity abierto. No escribas código.»* |

## Otros agentes y conectar a mano

Después del paso A, escribe `unity mcp configure <name> --project-path "C:\SimuLean"`, vuelve a abrir el agente y haz el paso C. `unity mcp configure --list` muestra los nombres: `cursor`, `vscode` (este, desde dentro de la carpeta de SimuLean)…

Para la aplicación de Claude, solo si el paso B no ha funcionado, el nombre es `claude`. Si sigue sin herramientas, mira en *Settings ▸ Developer ▸ Edit Config*: si ahí no está `unity`, la orden ha escrito en otro fichero. Usa la versión de terminal.

## Y ahora

[Hacer un modelo con una IA](https://github.com/simulean/SimuLean/wiki/Hacer-un-modelo-con-una-IA): cómo describir tu sistema y cómo comprobar lo que construye. Para darle a un agente todas las herramientas de Unity y el código, mira [Desarrolladores](https://github.com/simulean/SimuLean/wiki/Desarrolladores#una-ia-con-vía-libre).

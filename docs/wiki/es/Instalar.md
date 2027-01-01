En inglés: [Install](https://github.com/simulean/SimuLean/wiki/Install)

SimuLean es un proyecto de Unity. Instalas Unity, descargas SimuLean y lo abres con Unity. No hay que programar nada.

## Antes de empezar

- **El ordenador.** Windows 10 (versión 21H1 o posterior) o Windows 11, que es lo que usamos nosotros; macOS 13 o posterior; o Ubuntu 22.04 o 24.04. Al menos 8 GB de memoria, y más para modelos grandes ([la lista de Unity](https://docs.unity.com/en-us/engine/6000.6/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements), en inglés).
- **El disco.** El editor de Unity ocupa unos 8 GB en Windows. Deja unos 20 GB libres para el editor, el proyecto y lo que Unity prepara a partir de él.
- **La conexión.** La necesitas para las descargas y la primera vez que abras el proyecto, porque Unity descarga algunos de sus propios paquetes.

## Paso a paso

1. **Descarga SimuLean.** En la [última versión](https://github.com/simulean/SimuLean/releases/latest), en *Assets*, elige *Source code (zip)*. Los demás ficheros no te hacen falta.
   Descomprímelo en una carpeta de ruta corta que no sincronice ningún programa, como `C:\SimuLean`.
2. **Instala [Unity Hub](https://unity.com/download)**, el programa que instala y abre Unity.
3. **Inicia sesión y obtén una licencia.** El Hub te pide una cuenta de Unity y después una licencia. Unity tiene planes gratuitos para aprender y para enseñar: mira [cuál es el tuyo](https://unity.com/products).
4. **Instala el editor, versión 6000.6.4f1.** Tiene que ser esa: si el Hub te ofrece otra, no la instales. Si no aparece en su lista, está en el [archivo de descargas](https://unity.com/releases/editor/archive) de Unity.
   No necesitas ninguno de los módulos adicionales que ofrece (Android, web…).
5. **Abre el proyecto.** En el Hub, *Add project from disk*; elige la carpeta que has descomprimido y ábrela.
   La primera vez tarda varios minutos, porque Unity prepara todos los modelos 3D. Después se abre mucho más deprisa.
6. **Abre la ventana de SimuLean**: menú *SimuLean ▸ Open SimuLean* (Ctrl+Mayús+L).

![La ventana de SimuLean al abrirse: sus pestañas, la propuesta de un primer tutorial y los primeros de la lista](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-window.png)

## ¿Ha ido bien?

Sí, si se cumplen estas tres cosas:

- En la barra de menús de Unity hay un menú **SimuLean**.
- La ventana de SimuLean tiene las pestañas *Models* (modelos), *Build* (construir), *Data* (datos), *Experiments* (experimentos), *Results* (resultados) y *Settings* (ajustes).
- *SimuLean ▸ Tutorials ▸ First Model* abre una tarjeta en la escena. Ya puedes seguir con [tu primera hora](https://github.com/simulean/SimuLean/wiki/Tu-primera-hora).

## Paquetes de contenido

SimuLean trae todos sus elementos y los tutoriales (solo *Roads from a Map* necesita un paquete, *Roads*). Los modelos 3D y los ejemplos de cada sector vienen en **paquetes de contenido** (*packs*), que descargas solo si los quieres:
Airport, Automotive, Continuous, Education (prácticas para un curso), Healthcare, Ports, Roads, Shipbuilding y Showcases. Los más grandes ocupan unos 100 MB. Los modelos 3D, como los ejemplos, son de Javier Pernas-Álvarez y Diego Crespo-Pereira.

- Lo más fácil: en *Models ▸ Examples*, pulsa **Install…** en el ejemplo que quieras. Te dice qué necesita y cuánto ocupa, y pregunta antes de descargar.
- De uno en uno: *Build ▸ Library ▸ Pack content* e **Install** al lado del paquete. En *Showcases* el botón es **Choose…**: marca los que quieras.

## Si algo va mal

| Lo que ves | Qué hacer |
|---|---|
| El Hub dice que falta el editor que necesita el proyecto, u ofrece abrirlo con otra versión | Instala la 6000.6.4f1, como se explica arriba. No abras el proyecto con otra versión: Unity lo convertiría. |
| El Hub no abre el proyecto, o dice que no hay una licencia válida | En las preferencias del Hub, busca *Licenses* y añade una. |
| El Hub dice que la carpeta no es un proyecto de Unity | Has elegido la carpeta de encima o la de debajo. La buena tiene dentro las carpetas `Assets`, `Packages` y `ProjectSettings`. |
| La primera vez, Unity parece atascado en una barra de progreso | Está importando. Déjalo. Si en media hora no se mueve nada, ciérralo y vuelve a abrirlo: sigue por donde iba. |
| Unity te propone entrar en *Safe Mode* (modo seguro), o no aparece el menú SimuLean | Hay código que no se ha compilado. Comprueba la versión del editor y que el zip se descomprimió entero. Luego abre *Window ▸ General ▸ Console* y manda el primer mensaje en rojo ([al foro](https://github.com/simulean/SimuLean/wiki/Ayuda-y-comunidad)). |
| Errores de paquetes que no se pueden descargar | Unity no llega a su servidor. Comprueba la conexión, o pregunta por el proxy a tu servicio de informática. |
| Errores de rutas demasiado largas, al descomprimir o al importar | Lleva el proyecto a una ruta más corta, como `C:\SimuLean`. |
| Un ejemplo se abre y le faltan piezas | Su paquete no está instalado. Instálalo, como se explica arriba. |
| Un paquete no se descarga | Descarga su fichero (`SimuLean-<Pack>-<version>.unitypackage`) de la misma versión que tu SimuLean y usa *Pack content ▸ Install from file…* |
| El primer experimento tarda más que los siguientes | Solo esa vez, SimuLean descarga el pequeño programa que ejecuta los experimentos fuera de Unity (unos 40 MB). En un Mac con procesador Intel se ejecutan dentro de Unity. |

¿Se abre, pero un modelo no hace lo que esperas? [Qué mirar](https://github.com/simulean/SimuLean/blob/main/docs/guide/troubleshooting.md) (en inglés).

## Y ahora

1. [Tu primera hora](https://github.com/simulean/SimuLean/wiki/Tu-primera-hora): un modelo pequeño, uno grande y una pregunta con respuesta. Si no conoces una palabra, búscala en [Las palabras](https://github.com/simulean/SimuLean/wiki/Las-palabras).
2. [Diez cosas que confunden](https://github.com/simulean/SimuLean/wiki/Diez-cosas-que-confunden), antes de fiarte de un resultado.
3. Cuando te haga falta: [cambiar el aspecto](https://github.com/simulean/SimuLean/wiki/Cambiar-el-aspecto), con otros modelos 3D o con tu plano, y [enviar un modelo](https://github.com/simulean/SimuLean/wiki/Enviar-un-modelo).

Si ya tenías un SimuLean anterior, mira en [Versiones](https://github.com/simulean/SimuLean/wiki/Versiones) cómo traer tus modelos.
Para preparar un aula, mira [El aula de ordenadores](https://github.com/simulean/SimuLean/wiki/Aula-de-ordenadores).
Para conectar Claude, ChatGPT u otra IA, mira [Conectar una IA](https://github.com/simulean/SimuLean/wiki/Conectar-una-IA): en un Mac hace falta macOS 14. Para Python o C#, mira [Desarrolladores](https://github.com/simulean/SimuLean/wiki/Desarrolladores).

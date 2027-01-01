En inglés: [Versions](https://github.com/simulean/SimuLean/wiki/Versions)

Usa la última versión, de la [página de versiones](https://github.com/simulean/SimuLean/releases/latest). Pero si estás a mitad de un curso o de un estudio, sigue con la que tienes hasta que termine.

Apunta cuál es y cítala: cada versión tiene [su propio DOI](https://github.com/simulean/SimuLean/wiki/Investigar#para-citar-simulean). Desde la 1.6.1, la ficha de un modelo dice con qué versión se guardó por última vez.

## Qué significan los números

| Si pasas de | Qué puedes esperar |
|---|---|
| la 1.6.1 a la 1.6.2 | Correcciones y añadidos. Tus modelos siguen funcionando y, con semilla, dan los mismos resultados, salvo que se corrija una cifra equivocada. Las notas dicen cuál. Para cerrar un agujero de seguridad puede que se rechace algo que antes se admitía: las notas dicen qué hacer en su lugar. |
| la 1.6 a la 1.7 | Los resultados con semilla pueden cambiar. Las notas lo dicen al principio. |
| la 1 a la 2 | Puede que algo haya desaparecido. |

Las notas están en la página de cada versión y en el [registro de cambios](https://github.com/simulean/SimuLean/blob/main/CHANGELOG.md), en inglés.

## Pasar a una versión nueva

Una versión nueva es una carpeta nueva, entera. Va al lado de la antigua, nunca encima: la carpeta antigua es tu camino de vuelta.

1. Lee las notas, empezando por *Breaking* (lo que deja de funcionar).
2. Descarga la versión nueva y ábrela, como en [Instalar](https://github.com/simulean/SimuLean/wiki/Instalar#paso-a-paso). Fíjate en qué versión de Unity pide.
3. Instala otra vez [tus paquetes](https://github.com/simulean/SimuLean/wiki/Instalar#paquetes-de-contenido).
4. Trae tus modelos:
   - **Uno o unos pocos**, desde la 1.6.1: *Export…* en la versión antigua y *Open file…* en la nueva ([cómo se hace](https://github.com/simulean/SimuLean/wiki/Enviar-un-modelo)).
   - **Todos**: cierra Unity y copia de la carpeta antigua a la nueva lo que tengas de esta lista.
5. Abre cada modelo y pasa *SimuLean ▸ Model Check*.
6. Ejecútalo y compáralo con la versión antigua: las medias con sus intervalos, no una sola ejecución.

| Qué copiar | Qué es |
|---|---|
| `Assets/SimuLeanModels`, y `SimuLeanModels.meta`, que está al lado | Tus modelos |
| Tus ficheros de `Assets/SimuLean.UserLogic`, cada uno con su `.meta` | Tus reglas de elección |
| `Assets/SimuLeanCharts`, y su `.meta` | Las gráficas que has guardado |
| `SimuLeanData` | La base de datos del proyecto |
| `SimuLeanResults` | Los resultados que has exportado |
| `ProjectSettings/SimuLeanSettings.json` | Los ajustes de SimuLean, si los has cambiado |
| Tus modelos 3D e imágenes, con sus `.meta` | El aspecto de tus modelos |

No te dejes los ficheros `.meta`: Unity los usa para encontrar las cosas.

## Volver atrás

Abre la carpeta antigua: tus modelos están ahí como los dejaste. Un modelo guardado en una versión más nueva puede no funcionar en una anterior, así que no lo lleves de vuelta.

## Lo que no se mezcla

Los paquetes, el programa que ejecuta los experimentos (*runner*) y los ficheros de Python son de una versión concreta. Descárgalos de la misma que tu SimuLean, y después de cambiar de versión vuelve a exportar los modelos que uses desde Python.

## Modelos de la 1.5

La mayoría se abren y funcionan. Con semilla dan otros números, porque la 1.6 genera los números aleatorios de otra manera: compara las medias. Hay tres cosas distintas:

- **Una ruta de reparto (*milk run*) a demanda.** Ese modo ya no existe. El modelo se abre, pero no se ejecuta hasta que eliges: un equipo con capacidad y rondas, o rutas fijas, que dan otros resultados. SimuLean 1.5.1 lo sigue ejecutando como antes.
- **El antiguo clasificador de bandas cruzadas (*cross-belt sorter*).** Sus piezas no se dibujan. Los resultados no cambian.
- **Las piezas antiguas de *Shipbuilding*.** Se conservan, pero la Library ya no las ofrece.

Probamos modelos desde la 1.5. Con uno anterior, sigue los mismos pasos y compara sus resultados.

## Si algo va mal

Sigue con la versión antigua y [cuéntanoslo](https://github.com/simulean/SimuLean/wiki/Ayuda-y-comunidad): las dos versiones, lo que dice *Model Check* y, si puedes, el modelo.

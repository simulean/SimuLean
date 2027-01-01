En inglés: [Send a Model](https://github.com/simulean/SimuLean/wiki/Send-a-Model)

SimuLean guarda un modelo en **un solo fichero**, para enviarlo por correo o para entregarlo. La otra persona lo abre en su SimuLean.

## Enviarlo

1. En *Models ▸ My models*, pulsa **Export…** en la fila del modelo. Si es el que tienes abierto, también sirve *SimuLean ▸ Export Model…*
2. Si tiene cambios sin guardar, pulsa *Save and export*.
3. Elige dónde guardarlo. Obtienes un fichero con el nombre de tu modelo: `Workshop.simulean`.

El fichero es una copia. Tu modelo sigue donde está, y lo que cambies después no estará en el fichero: vuelve a exportarlo.

**Lleva** el modelo con su ficha, sus distribuciones en planta y sus experimentos, sus ficheros de datos, sus reglas de elección y los modelos 3D tuyos que usa.
**No lleva** los resultados que has guardado ni el contenido de los paquetes. Tampoco van otras cosas, y SimuLean te dice cuáles al exportar: los ficheros de datos que están fuera del proyecto, las tablas que se leen de la base de datos del proyecto, el código C# tuyo que está fuera de la carpeta del modelo y no es una regla de elección, y los programas, como un planificador que hayas registrado.

Hace falta la versión 1.6.1 o posterior en los dos ordenadores. Dile a la otra persona cuál tienes y qué paquetes usa el modelo.

## Abrir uno que te envían

El fichero no se abre con doble clic: SimuLean no es un programa independiente, funciona dentro de Unity. Así que:

1. Abre tu proyecto de SimuLean en Unity. Si no lo tienes, [instala SimuLean](https://github.com/simulean/SimuLean/wiki/Instalar) primero.
2. En *Models ▸ My models*, pulsa **Open file…**, o elige *SimuLean ▸ Open Model File…*, y busca el fichero `.simulean`.

Aparece en *My models* como una copia tuya. No cambian ni el fichero ni el modelo de la otra persona, y nunca sustituye a un modelo tuyo: si ya tienes uno con ese nombre, el nuevo se llama `Workshop_2`. Si alguien le ha cambiado el nombre al fichero, el modelo toma ese nombre. Para devolvérselo, expórtalo.

Puede que SimuLean te pregunte algo antes de abrirlo:

| Lo que dice | Qué hacer |
|---|---|
| El modelo necesita un paquete que no tienes | Deja que SimuLean lo instale. Sin él, el modelo se abre, pero algunos objetos no se dibujan. |
| Se hizo con una versión posterior a la tuya | Actualiza antes SimuLean. En tu versión puede dar otros resultados, o no funcionar. |
| Trae código que ha escrito otra persona | El código puede hacer en tu ordenador todo lo que puedes hacer tú. Ábrelo solo si te fías de quien lo envía. El código que no funciona en tu proyecto se rechaza. |
| Hace algo más que simular | El modelo no tiene código, pero pondría en marcha tu planificador, llamaría a un método, leería de otro ordenador o abriría una base de datos de fuera de tu proyecto. SimuLean te dice qué. Ábrelo solo si sabes por qué lo hace y te fías de quien lo envía. |

Un fichero que lleva un programa dentro se rechaza. Si el modelo dice qué programa hace sus vídeos (*Ffmpeg Path*, en una grabadora), ese dato se quita y SimuLean te avisa.

Antes de borrar un modelo, lee la pregunta: si dos modelos llegaron con el mismo código, el segundo usa el del primero, y SimuLean te dice cuál es.

## Enseñárselo a alguien que no tiene SimuLean

No puede abrir el modelo, pero sí verlo:

- **Los resultados**: *Results ▸ Export ▸ Report of this view* escribe una página con las gráficas y las tablas. Se abre en cualquier navegador.
- **Cómo funciona**: *SimuLean ▸ Model Map* y después *Export* escribe un diagrama con las decisiones en frases, también para el navegador.
- **El modelo en marcha**: un vídeo. SimuLean tiene una [grabadora](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Optional_Runtime_Tools.md#speed-profile-and-recorder) que sigue las vistas de cámara que elijas; también sirve la de tu ordenador.
- **Para calcular con él, sin Unity**: *Experiments ▸ Export for Python…* escribe el modelo para [un programa de Python](https://github.com/simulean/SimuLean/blob/main/Tools/Python/README.md). Se ejecuta, pero no hay nada que ver. Esta guía y la de la grabadora están en inglés.

En inglés: [Running the Class](https://github.com/simulean/SimuLean/wiki/Running-the-Class)

Para quien da la asignatura y ya ha elegido un [plan de curso](https://github.com/simulean/SimuLean/wiki/Docencia-con-SimuLean#planes-de-curso).

## Una versión para todo el cuatrimestre

Todo el mundo usa el mismo SimuLean y el mismo Unity hasta que termine el cuatrimestre, aunque salga una versión nueva. Escribe la versión en tu primer enunciado. Qué cambia de una a otra, y cómo pasar a la nueva, está en [Versiones](https://github.com/simulean/SimuLean/wiki/Versiones).

## Grupos

Dos estudiantes por ordenador funciona bien: uno construye, el otro comprueba con el enunciado delante, y luego se cambian.
Dos personas no pueden trabajar en un mismo modelo a la vez. En un proyecto de tres o cuatro, cada uno puede construir una versión para compararlas, o se reparten el trabajo: modelo, datos, experimentos, informe.

## Cuando alguien se atasca

En este orden:

1. *SimuLean ▸ Model Check* enumera lo que está mal en el modelo.
2. En un tutorial, **Do it for me** hace el paso.
3. [Diez cosas que confunden](https://github.com/simulean/SimuLean/wiki/Diez-cosas-que-confunden).
4. Alguien de la clase, y después tú.

En un tutorial, si se alarga demasiado, **See it finished** abre el modelo con el que termina, y se sigue desde ahí. Apunta dónde se atascan: te servirá el año que viene, y [a nosotros](https://github.com/simulean/SimuLean/wiki/Ayuda-y-comunidad) también.

## Qué entregan los estudiantes

- **El modelo**, en un solo fichero: **Export…**, en la fila del modelo, en *Models ▸ My models*. Pide un nombre que te diga de quién es, como `Garcia_Variability.simulean`. Al abrirlo, el modelo toma el nombre del fichero.
- **Los resultados.** No van en ese fichero. *Results ▸ Export ▸ Report of this view* escribe una página web con las gráficas y las tablas. *Export* también da Excel y CSV.
- **La semilla**, para que obtengas los mismos números. En una ejecución, *Seed Mode* = *Fixed* y la *Seed*, en `SimClock`, el Simulation Clock (el reloj del modelo). En un experimento, la *Random Seed* de su pestaña *Runs*.
- **Lo que han dado por supuesto**: la ficha del modelo tiene un sitio para eso. Suele ser lo que mejor se puede calificar.

**Para abrir un modelo**, pulsa **Open file…** en *My models*. Entra como una copia tuya, separada de las demás, aunque dos estudiantes hayan usado el mismo nombre o hayan partido del mismo ejemplo. Su fichero no cambia. Hay más en [Enviar un modelo](https://github.com/simulean/SimuLean/wiki/Enviar-un-modelo).

## Calificar

Cada [práctica](https://github.com/simulean/SimuLean/wiki/Practicas) tiene su guía de calificación. Para un proyecto puedes usar el mismo reparto, sobre 10:

| Parte | Puntos |
|---|---|
| Qué han supuesto, y qué supuesto importa más | 2 |
| La comprobación del modelo | 2,5 |
| La explicación de los resultados | 3,5 |
| Las cifras, con sus intervalos | 1,5 |
| Un informe claro | 0,5 |

Con muchos estudiantes, califica dos prácticas y el proyecto, y revisa el resto en clase. Califica a partir de los informes, y abre un modelo solo cuando dudes de una cifra o de una explicación.

## Agentes de IA en clase

Una IA puede construir un modelo de SimuLean a partir de una descripción, en poco tiempo, y el modelo puede parecer correcto y no serlo. Así que el ejercicio no es conseguir el modelo: **el ejercicio es comprobarlo.**
[Conectar una IA](https://github.com/simulean/SimuLean/wiki/Conectar-una-IA) explica cómo ponerla en marcha, y [Hacer un modelo con una IA](https://github.com/simulean/SimuLean/wiki/Hacer-un-modelo-con-una-IA), el método, con un ejemplo que puedes usar tal cual.

Encaja después de la tercera semana del curso, o como tercera sesión del corto. Prueba antes la conexión en un ordenador del aula: necesita programas y una cuenta que quizá no haya allí.

Si los estudiantes usan una IA, el modelo ya no demuestra que hayan entendido. **Evalúa lo que preguntaron, lo que comprobaron y lo que saben explicar.** Pide:

1. **La descripción** que dieron, con la plantilla completa, y su primera versión.
2. **Los supuestos**: cuáles venían de la IA, cuáles aceptaron, cuáles cambiaron, y por qué.
3. **El cálculo a mano**, hecho antes de la ejecución, junto al resultado.
4. **Las comprobaciones**: cuáles hicieron y qué encontraron. Un error encontrado y explicado vale más que un modelo «sin errores».
5. **El modelo** y los ajustes de la ejecución, para que puedas repetirla.
6. **La respuesta** a la pregunta, con su intervalo y con lo que les haría cambiar de opinión.

Algunas maneras de hacerlo en clase:

- **Encuentra el error.** Dales un modelo que funciona y que tiene un solo error: la unidad de tiempo, una tasa puesta como intervalo, una cola de 5. Tienen que encontrarlo sin la IA y decir cómo lo supieron.
- **Dos modelos de un mismo sistema.** Dos grupos describen a la IA el mismo sistema por separado. ¿Por qué no coinciden los resultados?
- **Cinco minutos de conversación.** Cambia un número delante de ellos y pregunta qué va a pasar antes de ejecutarlo.

Di desde el principio cuándo se permite una IA, y que hay que declararlo. Comprueba también que todos puedan disponer de una, y qué dice tu universidad sobre esto.

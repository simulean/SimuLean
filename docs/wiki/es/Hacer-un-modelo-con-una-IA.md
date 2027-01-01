En inglés: [Build a Model with an AI](https://github.com/simulean/SimuLean/wiki/Build-a-Model-with-an-AI)

Describes un sistema con tus propias palabras, y una IA construye el modelo, lo ejecuta y te cuenta el resultado. Si aún no la has conectado, empieza por [Conectar una IA](https://github.com/simulean/SimuLean/wiki/Conectar-una-IA).

**Lo único que hay que recordar.** El peligro no es que la IA falle. Es que te dé un modelo que funciona, que parece correcto y que responde mal.
En [el estudio de SimuLean con agentes de IA](https://doi.org/10.48550/arXiv.2611.10602), 93 de 108 intentos dieron un modelo válido. De los otros 15, 13 eran de esa clase, y nada avisaba de ello; dos no dieron ningún modelo. Por eso comprobar es parte del trabajo.

**En esta página:** [1. Describe](#1-describe) · [2. Que diga lo que da por supuesto](#2-que-diga-lo-que-da-por-supuesto) · [3. Construye por partes](#3-construye-por-partes) · [4. Comprueba el modelo](#4-comprueba-el-modelo) · [5. Ejecuta](#5-ejecuta) · [6. Cuestiona el resultado](#6-cuestiona-el-resultado) · [Parar y seguir otro día](#parar-y-seguir-otro-día) · [Lo que suele salir mal](#lo-que-suele-salir-mal)

## Los seis pasos

Los seis pasos son un ciclo: después del último, cambia una cosa y da otra vuelta. Los errores se descubren en el 2, el 4 y el 6, que son los que la gente suele saltarse.

Empieza cada conversación con:

> Lee AGENTS.md y trabaja solo con los comandos de SimuLean. Vamos a construir un modelo juntos.

## 1. Describe

Donde tú no digas nada, la IA pondrá algo razonable, y no siempre preguntará. Completa esto y escribe *«no lo sé»* donde no lo sepas.

```text
LA PREGUNTA       Qué tengo que decidir, y entre qué alternativas.
QUÉ ENTRA         Qué llega, cada cuánto, de forma regular o al azar. ¿Hay varios tipos?
LOS PASOS         En orden. De cada uno: quién o qué lo hace, cuántos a la vez, cuánto
                  tarda (mínimo, lo más habitual, máximo).
LA ESPERA         Dónde esperan, cuántos caben, quién va primero y qué pasa si se llena.
LAS PERSONAS      Cuántas son, qué comparten, turnos y descansos.
QUÉ SALE MAL      Averías, trabajo que se repite, gente que se va.
EL TIEMPO         La unidad. Cuánto dura un día. ¿Empieza vacío?
LAS MEDIDAS       Qué quiero saber, con su significado exacto.
LO QUE SÉ         Cifras reales con las que comparar.
LO QUE DEJO FUERA Lo que no incluyo a propósito.
```

Un ejemplo, ya completo:

```text
LA PREGUNTA       Una sala de análisis de sangre. ¿Compensa una tercera enfermera?
QUÉ ENTRA         Pacientes, al azar, uno cada 4 minutos de media. Todos iguales.
LOS PASOS         1. Registro: un mostrador, un paciente a la vez; 2, 3 o 5 minutos.
                  2. Extracción: dos enfermeras, un paciente cada una; 5, 6 o 10 minutos.
LA ESPERA         Una sala antes de cada paso. Siempre hay sitio. Por orden de llegada.
LAS PERSONAS      Una persona en el mostrador y dos enfermeras, siempre presentes.
QUÉ SALE MAL      Nada, por ahora.
EL TIEMPO         Minutos. Un día de 8 horas (480 minutos), que empieza vacío.
LAS MEDIDAS       Espera media antes del registro y antes de la extracción, en minutos.
                  Pacientes que terminan en el día. Ocupación del mostrador y de las enfermeras.
LO QUE SÉ         Vienen unos 120 pacientes al día.
LO QUE DEJO FUERA Los desplazamientos, y los últimos pacientes que siguen dentro al acabar el día.
```

## 2. Que diga lo que da por supuesto

> Antes de construir nada, dime: ¿cómo vas a modelar cada paso, y con qué elemento? ¿Qué has supuesto que yo no haya dicho? ¿Qué falta o es ambiguo? No construyas hasta que te responda.

Cada supuesto que no firmarías es un error que te ahorras. Cuando estés de acuerdo:

> Escribe estos supuestos en la ficha del modelo (model card).

## 3. Construye por partes

> Construye solo el primer paso, desde las llegadas hasta el registro. Valídalo, ejecuta un día y enséñame los números. Después para.

Una parte pequeña se puede comprobar. Un hospital entero de golpe, no.

## 4. Comprueba el modelo

Cuatro comprobaciones, de la más rápida a la mejor.

**Calcúlalo a mano, antes de ver el resultado.** En el ejemplo:

- Pacientes: 480 ÷ 4 = **120** al día.
- El mostrador tarda (2 + 3 + 5) ÷ 3 = 3,33 minutos, y llega un paciente cada 4: ocupado 3,33 ÷ 4 = **83 %**.
- Una enfermera tarda (5 + 6 + 10) ÷ 3 = 7 minutos, y hay dos: ocupadas 7 ÷ (2 × 4) = **88 %**. Con tres, **58 %**.

Un día que empieza vacío da un poco menos. Un modelo que dice 40 % no es este sistema.

**Lee tú el modelo.** *SimuLean ▸ Model Map* lo dibuja, con sus decisiones escritas en frases. *SimuLean ▸ Model Check* enumera los problemas. Compara con tu descripción la unidad de tiempo (en `SimClock`, el Simulation Clock) y todos los tiempos, números de servidores y tamaños de cola. ¿Hay algo que no pediste?

**Prueba casos con respuesta conocida.** Sin llegadas: no debería salir nada. Todos los tiempos fijos: sin sorpresas. Un paso muy lento: la cola debería formarse ahí.

**Compáralo con la realidad.** El modelo debería dar algo parecido a las cifras del mes pasado *antes* de que cambies nada. Si no las tienes, haz que lo construyan otra vez, aparte: en una conversación nueva, u otra persona de clase. Donde no coincidan, uno de los dos está mal.

No dejes que la IA corrija su propio examen: con *«¿está bien?»* consigues un *sí*. Pide cosas que puedas ver:

> Haz una tabla con todos los elementos, sus tiempos, su capacidad y adónde envían las piezas, leyéndolo del modelo y no de nuestra conversación.

> ¿Qué tendría que ser cierto para que este resultado estuviera mal? Comprueba cada punto en el modelo.

> Sigue a un paciente por el modelo, con la hora de cada evento.

## 5. Ejecuta

> Ejecuta 20 réplicas de 480 minutos con 2 y con 3 enfermeras, con las mismas semillas. Dame cada medida con su intervalo de confianza al 95 %, y dime la semilla, la duración y el periodo de calentamiento que has usado.

## 6. Cuestiona el resultado

Esto es lo que da el ejemplo:

| | 2 enfermeras | 3 enfermeras |
|---|---|---|
| Espera antes del registro (min) | 7,4 ± 1,9 | 7,4 ± 1,9 |
| Espera antes de la extracción (min) | 2,7 ± 0,9 | 0,0 |
| Pacientes que terminan | 112 ± 4 | 113 ± 4 |
| Ocupación del mostrador | 81 % | 81 % |
| Ocupación de las enfermeras | 82 % | 56 % |

La tercera enfermera elimina una espera de menos de 3 minutos. La espera larga está en el mostrador, por el que nadie había preguntado. Así que pregunta:

> ¿Dónde esperan más los pacientes, y por qué? ¿Qué cambiarías en vez de añadir una enfermera? Pruébalo.

## Parar y seguir otro día

La próxima conversación no recordará esta. Antes de parar:

> Guarda el modelo y escribe en su ficha lo que hemos decidido y lo que queda por hacer.

Otro día, abre el modelo en Unity (*Models ▸ My models*) y el agente en la misma carpeta, y pega:

> Lee AGENTS.md. Después lee el modelo abierto y su ficha, y dime qué representa, qué da por supuesto y qué queda por hacer. No cambies nada todavía.

Haz lo mismo cuando una conversación dé vueltas sin avanzar: es más rápido que discutir.
Si el agente se para a medias, en Unity no se pierde nada: guarda con Ctrl+S y sigue más tarde.

## Lo que suele salir mal

| Qué | Cómo se nota |
|---|---|
| **La unidad de tiempo.** Minutos tomados por segundos | El día termina enseguida, o no viene casi nadie |
| **Confundir tasa e intervalo.** «Cada 4 minutos» se convierte en 4 por minuto | El número de llegadas, comparado con tu cálculo a mano |
| **Una media sin su dispersión.** Tiempos fijos en vez de aleatorios | Apenas hay colas |
| **Descansos y turnos.** La máquina para en el descanso, y quien la lleva sigue contando como ocupado | La ocupación de las personas, comparada con tu cálculo a mano. En el estudio, cinco de esos 13 errores eran así |
| **Un tamaño de cola que nadie ha dado.** Las llegadas se paran cuando se llena | Menos llegadas de las calculadas |
| **Una medida que no es la tuya.** La espera en una cola en lugar de la espera en todas; los que llegaron en lugar de los que terminaron | Pregunta cómo se mide, elemento por elemento |
| **Una sola ejecución tomada por la verdad** | No hay ningún ± al lado del número |
| **Corrige una cosa y cambia otra** | Compara su tabla de elementos con la anterior |
| **Te da la razón.** Sugieres una causa, y la encuentra | Pregunta *por qué* antes de dar tu opinión |

## Más

- Para el profesorado, qué pedir a los estudiantes que usan una IA: [Dar la clase](https://github.com/simulean/SimuLean/wiki/Dar-la-clase#agentes-de-ia-en-clase).
- Lo que lee el propio agente: [AGENTS.md](https://github.com/simulean/SimuLean/blob/main/AGENTS.md) y [su forma de trabajar](https://github.com/simulean/SimuLean/blob/main/docs/agents/workflow.md), en inglés.
- Un error en sus respuestas: [la lista de errores](https://github.com/simulean/SimuLean/blob/main/docs/agents/errors.md), en inglés.
- [Diez cosas que confunden](https://github.com/simulean/SimuLean/wiki/Diez-cosas-que-confunden): la IA también cae en algunas.

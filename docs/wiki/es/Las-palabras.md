En inglés: [The Words](https://github.com/simulean/SimuLean/wiki/The-Words)

Las palabras que necesitas para seguir un tutorial: como aparecen en la pantalla y, entre paréntesis, en español. Otros simuladores usan otros nombres para las mismas ideas: los más habituales están en la última columna.

## El modelo

| En SimuLean | Qué es | En otros sitios |
|---|---|---|
| **Item** (pieza) | Lo que recorre el modelo: una pieza, un paciente, un pedido, un palé. | entidad, *token*, transacción |
| **Element** (elemento) | Una parte del modelo por la que pasan las piezas: una cola, una máquina, un almacén. | bloque, nodo, recurso fijo |
| **Connection** (conexión) | El camino de un elemento al siguiente. Su sentido es el que siguen las piezas. | enlace, conector, arco |
| **Source** (fuente) | Por donde entran las piezas en el modelo, al azar o según una tabla. | llegada, generador, *create* |
| **Queue** (cola) | Donde esperan las piezas. Tiene un número de plazas. | almacén intermedio (*buffer*) |
| **Multi-Server** (servidor múltiple) | Una máquina o un mostrador que atiende una o varias piezas a la vez. No tiene sala de espera propia. | servidor, procesador, actividad |
| **Combiner** (combinador) | Une una pieza principal con otras: un montaje, un kit. | ensamblador, *join*, *match* |
| **Sink** (sumidero) | Por donde salen las piezas del modelo. | salida, *dispose* |
| **Label** (etiqueta) | Un dato que lleva una pieza: su tipo, su prioridad, su fecha de entrega. | atributo |
| **Expression** (expresión) | Una fórmula corta, como `item.type == 'A'`, que decide o calcula algo. | fórmula |

## Quién trabaja y quién decide

| En SimuLean | Qué es | En otros sitios |
|---|---|---|
| **Team** (equipo) | Un grupo de personas, vehículos o grúas que comparten los elementos. | grupo de recursos, operarios, transportadores |
| **Member** (miembro) | Uno de los del equipo: una persona, una carretilla. | unidad de recurso |
| **Transport network** (red de transporte) | Los caminos y cruces que siguen los vehículos. | red de caminos, *guide path* |
| **List** (lista) | Un tablón donde se ofrece trabajo y del que cada máquina o persona toma lo que le conviene. | cola compartida, lista de despacho |
| **Signal** (señal) y **reaction** (reacción) | Un elemento avisa de que ha pasado algo y una reacción hace algo al respecto: «cuando se llene el almacén, para el suministro». | evento, disparador (*trigger*) |
| **Downtime** (parada) | Lo que detiene un elemento o un equipo: una avería, un turno, una parada prevista. | fallo, calendario, avería |
| **Planner** (planificador) | Un programa tuyo que decide quién hace qué dentro de un equipo. | *dispatcher*, programador externo |

## Ejecutar y comparar

| En SimuLean | Qué es | En otros sitios |
|---|---|---|
| **Headless run** (ejecución sin vista) | Una ejecución sin la vista 3D: solo los resultados, mucho más deprisa. | ejecución por lotes, modo rápido |
| **Seed** (semilla) | El número del que parten los tiempos aleatorios. La misma semilla da la misma ejecución. | secuencia aleatoria (*random stream*) |
| **Replication** (réplica) | El mismo modelo ejecutado otra vez con otros números aleatorios. Una réplica es un día posible; necesitas varias. | *run*, repetición |
| **Warm-up** (periodo de calentamiento) | El principio de una ejecución, que no cuenta en los resultados porque el modelo empieza vacío. | periodo transitorio |
| **Parameter**, **scenario**, **metric** (parámetro, escenario, métrica) | Lo que cambias, los valores que le das en cada caso y lo que mides. | factor, configuración, respuesta |
| **Experimenter** y **Optimizer** (experimentador y optimizador) | Uno compara los escenarios que tú le das. El otro busca por su cuenta los mejores valores. | gestor de experimentos, herramienta de optimización |
| **Model card** (ficha del modelo) | La página de notas de un modelo: qué representa, sus cifras, qué da por supuesto. | documentación del modelo |

Todos los elementos, en detalle: [referencia de elementos](https://github.com/simulean/SimuLean/blob/main/docs/guide/elements.md). Si vienes de otro programa, la guía tiene una tabla de
[lo que funciona de otra manera](https://github.com/simulean/SimuLean/blob/main/docs/guide/README.md#coming-from-another-tool). Las dos están en inglés.

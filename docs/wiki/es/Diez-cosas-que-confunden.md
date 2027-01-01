En inglés: [Ten Things That Confuse People](https://github.com/simulean/SimuLean/wiki/Ten-Things-That-Confuse-People)

## 1. Las ventanas de Unity y las de SimuLean

Unity es un editor general, y la mayoría de sus ventanas y menús no los vas a usar. Necesitas cinco sitios:

- la **ventana de SimuLean**: la biblioteca de elementos, tus modelos, los experimentos y los resultados;
- la vista **Scene** (escena), donde construyes, con la barra de SimuLean en la parte de abajo;
- el **Inspector**, con los ajustes de lo que tienes seleccionado;
- la **Hierarchy** (jerarquía), la lista de todo lo que hay en el modelo;
- la vista **Game**, donde lo ves funcionar en Play.

*SimuLean ▸ Modelling Layout* te los coloca.

## 2. Al hacer clic se conecta en vez de seleccionar

**Connect** (conectar) sigue activado. Se queda así hasta que lo dejas: pulsa *Connect* otra vez, o *Esc*.

![La vista Scene con Connect activado: su botón está en azul, en la barra de abajo, y un mensaje arriba dice cómo salir](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-connect.png)

## 3. Un ejemplo se abre como copia tuya

No puedes estropear un ejemplo. **Open** hace una copia, que encontrarás en *Models ▸ My models*. La próxima vez te pregunta: *Open my copy* (abrir mi copia), con tus cambios, o *New copy* (copia nueva), para empezar de cero.

## 4. Lo que cambié durante Play ha desaparecido

Unity funciona así: lo que cambias en la escena mientras se ejecuta vuelve a como estaba cuando paras. Primero para, luego cambia y después guarda con Ctrl+S. Si solo quieres probar valores, usa un experimento.

## 5. La unidad de tiempo

Un modelo nuevo cuenta en **segundos**. Si piensas en minutos, una máquina de «4» tarda 4 segundos y tu jornada de «480» termina en 8 minutos.
La unidad está en `SimClock`, el Simulation Clock (el reloj del modelo): *Seconds per Time Unit* (segundos por unidad de tiempo), donde 60 significa minutos. Ponla antes de escribir ningún tiempo, porque los que ya has escrito no se convierten.
Las personas y los vehículos son la excepción: con *Units* = *Physical*, un equipo va siempre en metros y segundos.

## 6. ¿Play o Run Headless?

**Play** es para mirar: ¿hace lo que yo quería? **Run Headless** (ejecutar sin vista), en el Simulation Clock, es para saber: la ejecución entera sin la imagen, mucho más deprisa. Es el mismo modelo, y la misma semilla da los mismos números.
Para comparar alternativas no uses ninguno de los dos: usa un experimento, que ejecuta cada una varias veces.

## 7. Cada vez que ejecuto salen otros números

Así tiene que ser: si no dices otra cosa, cada ejecución usa otros números aleatorios, como si fuera otro día. Para repetir una, pon *Seed Mode* (modo de la semilla) en *Fixed* (fija) en el Simulation Clock.
Por la misma razón, no decidas con una sola ejecución. Compara medias con sus intervalos.

## 8. Mi fuente crea menos piezas de las que le pedí

Si el elemento siguiente está lleno, una fuente (Source) con llegadas al azar **espera** con una pieza en la mano y no crea más hasta que puede pasarla. No se pierde ninguna, pero tampoco vienen más.
Para conservar todas las llegadas, pon después de la fuente una cola (Queue) con sitio de sobra; para contar las que no caben, [envíalas a otro sitio](https://github.com/simulean/SimuLean/blob/main/docs/guide/recipes.md#arrivals-and-demand).

## 9. La cola es corta, pero las piezas esperan

Un Multi-Server **no tiene cola propia**: ponle una Queue delante. Además, primero toma la pieza y después llama a una persona del equipo. Si no hay nadie libre, la pieza espera *dentro* de la máquina.
Mira el tiempo de la máquina en *WAITING_FOR_RESOURCE* (esperando un recurso), y no solo la cola.

## 10. ¿Dónde están mis resultados?

La pestaña *Results* muestra la última ejecución. **No se guarda** si no pulsas *Save* allí o la exportas. Una ejecución nueva ocupa su lugar, y al cerrar Unity se pierde.

---

Más cosas como estas, con sus razones: los puntos marcados con ⚠ en [cómo se ejecuta un modelo](https://github.com/simulean/SimuLean/blob/main/docs/guide/mechanics.md) y en la [referencia de elementos](https://github.com/simulean/SimuLean/blob/main/docs/guide/elements.md).
¿El modelo se para, o las cifras son raras? [Qué mirar](https://github.com/simulean/SimuLean/blob/main/docs/guide/troubleshooting.md). Estas guías están en inglés.
¿Falta la tuya? [Cuéntanosla](https://github.com/simulean/SimuLean/wiki/Ayuda-y-comunidad).

En inglés: [Your First Hour](https://github.com/simulean/SimuLean/wiki/Your-First-Hour)

Tres cosas, en este orden: construir un modelo pequeño, abrir uno grande y cambiarle una cosa.
Necesitas tener SimuLean [instalado](https://github.com/simulean/SimuLean/wiki/Instalar) y su ventana abierta (*SimuLean ▸ Open SimuLean*).

## 1. Construye un modelo pequeño (unos 10 minutos)

*SimuLean ▸ Tutorials ▸ First Model*. Una tarjeta en la escena te dice qué hacer y va marcando lo que ya está hecho. Está en inglés, con frases cortas.

![La vista Scene con cuatro elementos y la tarjeta del quinto paso, The way they go](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-first-model-card.png)

Haces una línea a la que llegan piezas, esperan, se procesan y se van. La ves funcionar, lees sus resultados y respondes a una pregunta con un experimento: ¿vale la pena un segundo servidor?

- **Do it for me** hace un paso por ti. **Skip** se lo salta. **Leave** cierra la tarjeta y recuerda por dónde ibas.
- Todo ocurre en un modelo aparte, así que no puedes estropear nada.

**En qué fijarse.** La máquina tarda 4 segundos y llega una pieza cada 5, de media. Le da tiempo de sobra y, aun así, se forma cola, porque las piezas no llegan de manera regular. Por eso simulamos.

![El modelo terminado: una fuente, una cola, una máquina y una salida, unidas por flechas](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-first-model.png)

## 2. Abre un ejemplo grande (unos 15 minutos)

1. En la pestaña *Models*, elige **Examples** y baja hasta **Showcases**.
2. Busca **AMR goods-to-person warehouse** (se llama *AMR Warehouse* hasta que se instala) y pulsa **Install…**. De los grandes, es el que menos ocupa: 8 MB. Cuando está listo, SimuLean lo abre.
3. Pulsa el botón **Play** ▶ de Unity. Los robots llevan estanterías a seis puestos de preparación de pedidos.

En Play:

- La barra de arriba tiene la pausa (Espacio), la velocidad (+ y −) y las vistas de la cámara.
- Arrastra para moverte por la planta, arrastra con el botón derecho para girar y usa la rueda para acercarte.
- Haz clic en un robot o en un puesto para ver qué está haciendo.
- El panel *Stations* ordena los puestos según lo ocupados que están.

Pulsa **Play** otra vez para parar. Lo que has abierto es [una copia tuya](https://github.com/simulean/SimuLean/wiki/Diez-cosas-que-confunden#3-un-ejemplo-se-abre-como-copia-tuya): el ejemplo original no cambia nunca.

## 3. Cambia una cosa (unos 20 minutos)

El almacén tiene 36 robots. **¿Hacen falta todos?** Escribe primero lo que crees.

1. En la pestaña *Experiments* pulsa **Create Experimenter** y después **Set up…**. Se abre la ventana de experimentos.
2. *Parameters* (lo que cambias): **+ Parameter**. La primera lista de la fila nueva no tiene nombre y pone *Element*: elige ahí *Team* (equipo). Aparece un campo *Team*: elige *Fleet* (la flota) y, en *What*, *Members* (miembros).
3. *Scenarios* (los casos que comparas): tres filas, con 12, 24 y 36 miembros. Ponle a cada fila un nombre que luego reconozcas en los resultados. Debajo de la tabla, pon *Runs of each scenario* (réplicas de cada escenario) a 10.
4. *Metrics* (lo que mides): el *output* del elemento *Pick 1* (los pedidos que ha terminado) y la *utilization* del equipo *Fleet* (la ocupación de los robots). También aquí, la lista sin nombre dice si es de un *Element* o de un *Team*.
   Ponle a cada una un nombre que luego reconozcas, como *Orders at Pick 1* y *Robots busy*. (Más adelante, en una fórmula, los espacios se escriben con _: `Orders_at_Pick_1`.)
5. **Run All**. Después abre la pestaña *Results*.

![La pestaña Scenarios de la ventana de experimentos, con tres filas: 12, 24 y 36 robots, con 10 réplicas cada una](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-scenarios.png)

Deberías obtener algo parecido a esto:

| Robots | Pedidos terminados en Pick 1 | Ocupación de los robots |
|---|---|---|
| 12 | 680 ± 10 | 85 % |
| 24 | 774 ± 6 | 76 % |
| 36 | 775 ± 6 | 53 % |

![La pestaña Results: una barra por escenario, con su intervalo; con 24 y con 36 robots se terminan los mismos pedidos](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-results.png)

Con 24 robots el puesto termina los mismos pedidos que con 36: no son los robots los que lo limitan. Con 12, sí.
Ahora haz tu propia pregunta. ¿Y si hay más pedidos? ¿Y si se tarda más en preparar cada uno?

## Y ahora

- La [ruta de aprendizaje](https://github.com/simulean/SimuLean/wiki/Ruta-de-aprendizaje): los demás tutoriales, de fácil a difícil.
- Un modelo tuyo: *SimuLean ▸ New Model…*, con la [guía de modelado](https://github.com/simulean/SimuLean/blob/main/docs/guide/README.md#building) (en inglés) al lado.
- Lo mismo, con una IA que construye mientras tú describes: [Hacer un modelo con una IA](https://github.com/simulean/SimuLean/wiki/Hacer-un-modelo-con-una-IA).
- Otro modelo 3D para una máquina, o uno tuyo: [Cambiar el aspecto](https://github.com/simulean/SimuLean/wiki/Cambiar-el-aspecto).
- Antes de fiarte de un resultado, lee [Diez cosas que confunden](https://github.com/simulean/SimuLean/wiki/Diez-cosas-que-confunden).

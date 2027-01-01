En inglés: [Change How It Looks](https://github.com/simulean/SimuLean/wiki/Change-How-It-Looks)

Una máquina en SimuLean es dos cosas: lo que hace y el modelo 3D que ves. Puedes cambiar el modelo 3D todas las veces que quieras.

**El aspecto no cambia los resultados**, con una excepción. Un equipo que anda (*Travel* = *Straight* o *Grid*) va hasta el sitio de la máquina en el que se coloca una persona, y ese sitio viene con el modelo 3D.
Si los desplazamientos cuentan en tu estudio, elige los aspectos antes de lanzar los experimentos.

**En esta página:** [Otro modelo](#dale-otro-modelo-a-una-máquina) · [Un modelo tuyo](#usa-un-modelo-tuyo) · [Ocultar una parte](#oculta-una-parte-o-no-dibujes-nada) · [Las piezas](#las-piezas) · [Personas y vehículos](#personas-y-vehículos) · [Tu plano](#pon-tu-plano-debajo) · [Pídeselo a una IA](#pídeselo-a-una-ia) · [Dónde encontrar modelos](#dónde-encontrar-modelos)

## ¿Está ya en la Library?

Míralo primero. En *Build ▸ Library* (la biblioteca de elementos), la flecha ▾ del Multi-Server despliega máquinas que ya traen su aspecto: *CNC Machine* (centro de mecanizado), *Paint Booth* (cabina de pintura), *Inspection Station* (puesto de inspección), *Weld Positioner* (posicionador de soldadura).
Son el mismo Multi-Server, con otro modelo 3D y otro tiempo típico: comprueba el tiempo.

## Dale otro modelo a una máquina

1. Selecciona la máquina y, en el Inspector, abre **Visual**.
2. En *3D model*, pulsa el circulito ⊙ y escribe un nombre, como `CncMachine`. Haz doble clic en el que quieras.

El modelo nuevo ocupa al momento el lugar del anterior. Si tienes varias máquinas seleccionadas, cambian todas.
Para volver atrás, pulsa **Ctrl+Z** o elige *None* (ninguno): la máquina queda otra vez como vino de la Library. *None* no la hace desaparecer; para eso, mira más abajo «Oculta una parte, o no dibujes nada».

![La misma máquina dos veces: con el aspecto que trae y como centro de mecanizado](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-look-before-after.png)

Los modelos de SimuLean, de Javier Pernas-Álvarez y Diego Crespo-Pereira, están en la ventana *Project*, en `Assets/SimuLean.Unity/Art/Models`. También puedes arrastrar uno desde ahí hasta *3D model*.

![El apartado Visual de la máquina: su modelo 3D, su giro, las partes ocultas y lo que muestra](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-look-inspector.png)

*3D model* dice qué modelo estás viendo; si está vacío, con una nota debajo, es la forma sencilla que trae el elemento. Algunas máquinas de la Library traen más de un modelo: elígelo por su nombre en *Look* (aspecto), justo debajo.

## Usa un modelo tuyo

**El fichero.** Guárdalo como **FBX** si puedes. Unity también lee OBJ, DAE y DXF. Un fichero `.blend` solo funciona si Blender está instalado en ese ordenador.
No lee STL, STEP ni glTF: ábrelos con otro programa, como Blender (gratuito), y guárdalos como FBX.

**Al proyecto.** Arrastra el fichero desde su carpeta a la ventana *Project*, dentro de `Assets`; créate allí una carpeta. Un OBJ viene con un fichero `.mtl`, y quizá con imágenes: tráelos todos juntos, o llegará sin colores.
Después arrástralo a *3D model*, como antes.

**El tamaño.** Unity cuenta en metros. Si la máquina sale enorme, el fichero estaba en milímetros, y un aviso debajo de *3D model* te dice cuánto mide: selecciona el fichero en la ventana *Project* y, en el Inspector, en *Model*, pon *Scale Factor* (factor de escala) a `0.001` y pulsa **Apply**. Si sale cien veces más grande de lo que debe, `0.01`.

**La orientación.** Las piezas atraviesan la máquina en el sentido de su flecha roja (X), y su frente, donde se coloca la persona, mira al lado contrario de la flecha azul (Z).
Si la tuya mira a otro lado, pon *Turn* (giro) a 90, 180 o 270.

**La posición.** Si queda al lado de su sitio, o medio hundida en el suelo, despliega la máquina en la *Hierarchy* (la lista de lo que hay en el modelo) con su flechita, selecciona **Model** y muévelo. Si después la giras o eliges otro modelo, esto se pierde: pon antes *Turn*.

**Dónde se coloca la pieza.** Si no dices nada, encima de la parte más grande del modelo 3D. Para elegir el sitio:

1. Haz clic con el botón derecho en la máquina, en la *Hierarchy* ▸ *Create Empty* (crear un objeto vacío), y mueve el objeto nuevo adonde debería estar la pieza.
2. Selecciona otra vez la máquina y, en *Visual*, arrastra ese objeto a *Item position* (posición de la pieza).

Con los modelos de SimuLean no hace falta: algunos traen marcados los sitios de las piezas y de las personas.

## Oculta una parte, o no dibujes nada

Está en *Visual*, debajo de *3D model*: abre **More of the look** (más sobre el aspecto).

- **Una parte del modelo**, como una tapa que no deja ver la pieza: pulsa *Hidden parts* (partes ocultas) y elígela por su nombre. Elígela otra vez para verla. En un OBJ o un FBX tuyo, las partes tienen que estar separadas en el fichero.
- **La máquina entera**: *Shows* (qué muestra) = *Nothing* (nada). *A mark on the floor* dibuja solo una marca en el suelo, para un paso que se hace en otro sitio. *Its model* devuelve la máquina.
- **Un Source, una Queue o un Sink** también admiten un *3D model*. El modelo conserva su tamaño aunque estires el elemento. El arco del Source o del Sink desaparece; la base de la Queue se queda, porque las piezas se apoyan en ella: desmarca *Show pad* para ocultarla.

## Las piezas

Selecciona el **Source** y, en *Visual*, pon un modelo en *Item prefab*: uno de `Assets/SimuLean.Unity/Prefabs/Items` (una cubeta, un palé, una jaula con ruedas), o un fichero tuyo.
Las piezas también toman de él su tamaño. Eso solo importa donde el tamaño cuenta, como un almacén con medidas o una carga que se apila; si no lo quieres, desmarca *Size from model*.

Pueden cambiar por el camino:

- **Después de una máquina**: pon el modelo nuevo en *Output look* (aspecto a la salida), en el *Visual* de esa máquina. Las piezas lo tienen desde que empieza el trabajo.
- **Otro color, tamaño o modelo en un momento dado**: en *Reactions* de la máquina pulsa **+ Reaction** y elige la acción *Set Item Look* (color y tamaño) o *Set Item Model* (modelo).
  Con *Only if* (solo si) puedes hacerlo solo en algunas piezas. [Todas las acciones](https://github.com/simulean/SimuLean/blob/main/Assets/Docs/Signals_And_Reactions.md) (esta guía y las demás a las que lleva esta página están en inglés).

## Personas y vehículos

Selecciona el equipo y pon otro modelo en *Member Prefab*. Los de SimuLean están en `Assets/SimuLean.Unity/Prefabs/ResourceMembers`: personal de taller, de enfermería y de medicina, carretilla elevadora, AGV, robots.
También sirve un modelo tuyo, pero se desliza: solo los de SimuLean andan o levantan cargas. La velocidad no cambia con el aspecto.

## Pon tu plano debajo

Ayuda a colocar las máquinas en su sitio, y la gente reconoce su planta. Es solo un dibujo: no cambia ningún resultado.

![Tres máquinas colocadas en su sitio sobre el plano de una planta](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-floor-plan.jpg)

**Con el propio dibujo** (DXF). SimuLean dibuja las líneas de las capas que elijas, a su tamaño.

1. En tu programa de CAD, guarda el dibujo como **DXF**. Si el tuyo es un DWG, ábrelo ahí y guárdalo como DXF.
2. En SimuLean, abre *SimuLean ▸ Floor Plan from a Drawing…* y pulsa **Choose…**.
3. Si la planta se ve diminuta, hay algo lejos de ella, como el cajetín: arrastra un rectángulo alrededor de la planta. *Whole Drawing* vuelve atrás.
4. Mide algo que conozcas, como una puerta, porque la unidad que dice un dibujo a menudo está mal. Pulsa **Set by a Distance…** y haz clic en sus dos lados. Si la distancia no es la real, escribe la real en metros y pulsa **Set**: todo el plano toma esa escala. Un muro largo es mejor que una puerta, si sabes cuánto mide.
5. Deja marcadas solo las capas que ayuden: muros, pilares, puertas. Pasa el ratón por encima de una capa para ver sus líneas en el plano. *None* quita todas las marcas, y luego marcas dos o tres.
6. Pulsa **Place It**.

El centro del plano queda en el centro de la escena; mueve o gira el objeto para ponerlo en otro sitio. Cuando cambie el dibujo, tráelo otra vez igual: ocupa el lugar del plano que había, donde lo habías puesto. **Ctrl+Z** vuelve atrás.
Los textos, las cotas y los sombreados no se dibujan, y de una forma rellena ves el contorno. La ventana dice cuántas cosas deja fuera. Si habla de objetos de un programa de arquitectura, los muros pueden estar entre ellos: descomponlos en tu programa de CAD, o exporta el dibujo con líneas sencillas.

![La ventana: una puerta medida en el plano, lo que mide en metros y las capas](https://raw.githubusercontent.com/simulean/SimuLean/main/docs/images/wiki-floor-plan-window.png)

**Con una imagen del plano**, cuando no tienes el dibujo.

1. En tu programa de CAD, guarda el plano como imagen PNG y recórtalo justo por los muros exteriores, sin el marco ni el cajetín. Apunta cuántos metros son, de ancho y de fondo.
2. Arrastra la imagen a la ventana *Project*, dentro de `Assets`.
3. En la ventana de SimuLean, en *Settings*, pulsa **Add** al lado de *Floor Plan Underlay*. Ya queda seleccionado.
4. En el Inspector, arrastra la imagen a **Texture** y marca **Picture**. En **Drawing Rect** escribe los metros: *W* es el ancho y *H*, el fondo.
5. Marca **Show In Editor**, o solo lo verás en Play.

La esquina inferior izquierda de la imagen queda en el centro de la escena.

**En los dos casos**, *Opacity*, en el Inspector, hace el plano más tenue y, en Play, la tecla **P** lo oculta.
Para comprobar la escala, pon una máquina en su sitio: tienen que medir más o menos lo mismo. Si una imagen grande se ve borrosa, selecciona la imagen en la ventana *Project*, elige un *Max Size* mayor y pulsa **Apply**.

El plano de una planta real suele ser confidencial, y va con el modelo cuando lo envías: pregunta antes.

## Pídeselo a una IA

Con una IA [conectada a Unity](https://github.com/simulean/SimuLean/wiki/Conectar-una-IA), díselo como se lo dirías a una persona:

> Muestra Machine 1 con la CNC Machine de la Library, y gírala para que su frente mire al pasillo.

> He puesto `Assets/My models/Press.fbx` en el proyecto. Úsalo para el elemento Press, comprueba su tamaño en metros y pon la pieza sobre su mesa.

> Pon rojas las piezas que salgan de Inspection con `item.ok == 0`. No cambies nada más en el modelo.

Después mira la escena. La IA lee bien los tamaños y los nombres, pero tú ves de un vistazo si una máquina está del revés.

## Dónde encontrar modelos

**Haz el tuyo, con una IA y Blender.** Así están hechos los modelos de la biblioteca de SimuLean: la IA escribe un pequeño programa y [Blender](https://www.blender.org), que es gratuito, construye con él el modelo.

1. Instala Blender (versión 5) y abre tu IA en la carpeta de SimuLean ([conectar una IA](https://github.com/simulean/SimuLean/wiki/Conectar-una-IA)).
2. Dale las medidas y, si la tienes, una foto:
   > Haz un modelo 3D de una taladradora de 1,2 m de ancho, 0,9 m de fondo y 2,1 m de alto, como dice Tools/Blender/README.md. Toma como patrón el script de la máquina CNC. Enséñame primero la vista previa rápida.
3. Mira las imágenes que hace y di qué hay que cambiar. Sigue hasta que te guste.
4. Pídele el modelo final y elígelo en *3D model*, como se explica arriba.

[Cómo se hacen los modelos de la biblioteca](https://github.com/simulean/SimuLean/blob/main/Tools/Blender/README.md#adding-an-asset) es un documento largo: es para que lo lea la IA, más que para ti.

**Usa uno que ya existe.** [Quaternius](https://quaternius.com) ofrece la mayoría de sus colecciones en dominio público (CC0): puedes usarlas para lo que quieras, también en clase o en un artículo. Lee la licencia que viene dentro de cada colección.

En cualquier otro sitio, lee la licencia antes de descargar. *Free* (gratis) quiere decir a menudo que mirarlo es gratis, o que tienes que citar a quien lo hizo, o que no puedes volver a compartirlo; y si publicas tu proyecto con un modelo dentro, lo estás compartiendo.
El modelo 3D de una máquina real suele pertenecer a su fabricante.

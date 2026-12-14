# Portal AI Host: guía del usuario

Portal AI Host ejecuta un modelo de IA en tu PC y lo comparte con tus aplicaciones Portal. Tus preguntas y archivos se quedan en tus
propios equipos. Esta guía explica todas las partes de la aplicación, qué hace cada ajuste y qué hacer cuando algo no funciona como se espera.

Los lugares donde va una imagen están marcados como `[screenshot: ...]`.

## Qué incluye la versión de la Store

- Descargar y ejecutar modelos de chat y de texto en tu PC, con un presupuesto de memoria y una ubicación (tarjeta gráfica, memoria o procesador).
- Compartirlos con las aplicaciones de Portal de este PC, con una solicitud de permiso para cada aplicación.
- Una pestaña de HomeLab que comprueba si tus servidores y dispositivos del hogar responden, y una página de Aplicaciones para las aplicaciones complementarias de Portal.
- Emparejar otros dispositivos de tu red doméstica y usar los modelos de este PC desde un portátil.
- Página de dispositivos: pausar un dispositivo, límites diarios, horas de silencio, qué modelos puede usar cada uno, modo de juego.
- Dos modelos a la vez para un dispositivo de confianza.
- Notificaciones, informes de errores (activados de forma predeterminada, se pueden desactivar) y tus datos guardados en tus propias máquinas.

- Creación de imágenes y vídeos, salida MP4 y unión de clips, y mejora de vídeo, en PCs con Intel y AMD (x64).
- Voces: de voz a texto, respuestas habladas y una nueva voz creada a partir de una grabación breve, solo cuando la persona ha dado su consentimiento.
  Las voces necesitan un PC con Intel o AMD (x64).
- La clave de acceso al relé (sección 13), ahora que el servicio de relé está actualizado.

**Todavía no en PCs con Arm:** creación de imágenes y vídeos, herramientas de vídeo y voces. Los modelos de chat y para compartir funcionan igual que en cualquier PC.
Sonido en vídeos MP4 usa el codificador de audio que viene con Windows; si tu PC no lo tiene, añade el
Windows Media Feature Pack en Configuración > Sistema > Características opcionales.

**Buscar en bibliotecas de fotos por significado:** las aplicaciones que usan el Host pueden pedirle que describa imágenes y palabras en un espacio compartido, así puedes buscar en una biblioteca de fotos por lo que aparece en las fotos, en muchos idiomas. Esto ocurre solo en este PC y necesita un PC con Intel o AMD (x64).

## Contenido

1. [Inicio rápido](#1-inicio-rápido)
2. [Requisitos del sistema, instalación, actualización y desinstalación](#2-requisitos-del-sistema-instalación-actualización-y-desinstalación)
3. [Cómo orientarte en la app](#3-cómo-orientarte-en-la-app)
4. [Modelos](#4-modelos)
5. [Aplicaciones y permisos](#5-aplicaciones-y-permisos)
6. [Probar](#6-probar)
7. [Configuración de rendimiento](#7-configuración-de-rendimiento)
8. [Notificaciones](#8-notificaciones)
9. [Permitir que otros dispositivos usen la IA de este PC](#9-permitir-que-otros-dispositivos-usen-la-ia-de-este-pc)
10. [Dispositivos de este PC](#10-dispositivos-de-este-pc)
11. [Control de modelos y dos modelos a la vez](#11-control-de-modelos-y-dos-modelos-a-la-vez)
12. [Usar tu PC de casa desde un portátil (modo cliente)](#12-usar-tu-pc-de-casa-desde-un-portátil-modo-cliente)
13. [Fuera de casa: el relay y la clave de acceso del relay](#13-fuera-de-casa-el-relay-y-la-clave-de-acceso-del-relay)
14. [Privacidad e informes de errores](#14-privacidad-e-informes-de-errores)
15. [Dónde se guardan tus datos, copia de seguridad y eliminación](#15-dónde-se-guardan-tus-datos-copia-de-seguridad-y-eliminación)
16. [Métodos abreviados de teclado](#16-métodos-abreviados-de-teclado)
17. [Solución de problemas y preguntas frecuentes](#17-solución-de-problemas-y-preguntas-frecuentes)
18. [Más adelante](#18-más-adelante)
19. [Soporte](#19-soporte)

---

## 1. Inicio rápido

1. Instala Portal AI Host desde Microsoft Store y ábrelo.
2. La ventana de bienvenida comprueba tu PC (memoria, tarjeta gráfica, espacio libre en disco) y recomienda un modelo. Elige
   **Iniciar con los ajustes recomendados** o **Descargar** para elegir el modelo tú mismo. **Elegir más tarde** lo omite.
3. Busque el icono de la bandeja junto al reloj. Portal AI Host espera ahí, en silencio. Haz clic para ver un estado rápido.
4. Abre **Probar** y haz una pregunta corta para comprobar que el modelo funciona.
5. La primera vez que una app de Portal quiera usar la IA, un aviso te pedirá que lo permitas o lo rechaces.

[screenshot: la ventana de bienvenida con el modelo recomendado]

Si usas un portátil y prefieres usar la IA de tu PC de casa, elige **Usar mi PC de casa** en la ventana de bienvenida. Consulta
[la sección 12](#12-usar-tu-pc-de-casa-desde-un-portátil-modo-cliente).

**Gratis o de pago:** Portal AI Host es gratis. No necesitas cuenta, inicio de sesión ni compra para ninguna función de esta guía.

---

## 2. Requisitos del sistema, instalación, actualización y desinstalación

### Requisitos

| | Mínimo | Recomendado |
|---|---|---|
| Windows | Windows 11 (21H2, compilación 22000) o posterior, x64 o Arm64 | Lo mismo |
| Memoria | 8 GB | 16 GB o más (32 GB o más para los modelos grandes) |
| Gráficos | Ninguno (entonces el modelo se ejecuta en el procesador, lo que es más lento) | Una tarjeta gráfica Vulkan con 8 GB de memoria de vídeo o más (AMD, NVIDIA o Intel) |
| Espacio libre en disco | 5 GB | 25 GB |

Cada modelo ocupa de 2 a 20 GB. Los PC con Arm64 ejecutan el modelo en el procesador. Solo necesitas conexión a internet
para descargar los modelos y para el relé; una vez que el modelo está en tu PC, funciona sin conexión.

### Instalar

Instálalo desde Microsoft Store. No hace falta nada más: ni Python, ni línea de comandos, ni otro software. El motor de IA
forma parte de la app.

### Iniciar con Windows

**Configuración > General > Iniciar con Windows** (desactivado de forma predeterminada, salvo por la opción «Iniciar con la
configuración recomendada» de la ventana de bienvenida, que lo activa). Cuando está activado, Portal AI Host queda en la
bandeja después de iniciar sesión, así las aplicaciones pueden usarlo nada más abrirse.
- Si el interruptor indica que solo está disponible en la aplicación instalada, estás usando una copia de desarrollo.
- Si lo desactivaste en el Administrador de tareas (Aplicaciones de arranque), vuélvelo a activar ahí.
- Si lo fija tu organización, el interruptor queda bloqueado.

### Actualizar

La Store actualiza la app. Después de una actualización, **Novedades** se abre una vez. Puedes volver a abrirlo desde el
menú de la app. Los modelos se quedan donde están, aunque actualices.

### Desinstalar

Quita la aplicación en **Configuración de Windows > Aplicaciones**. Los modelos que estén en la carpeta predeterminada se
guardan dentro de los datos de la propia app y se eliminan con ella. Una carpeta de modelos personalizada que hayas elegido
no se toca. Consulta la [sección 15](#15-dónde-se-guardan-tus-datos-copia-de-seguridad-y-eliminación) antes de desinstalar si quieres
conservar algo.

---

## 3. Cómo orientarte en la app

En el lado izquierdo están estas páginas. Cuando la ventana es estrecha, la lista se oculta detrás del botón de menú.

| Página | Para qué sirve | Método abreviado |
|---|---|---|
| Inicio | Estado, el modelo activo, el uso de memoria y la app que está usando IA ahora mismo | Ctrl+1 |
| Modelos | Descarga, usa y elimina modelos. Dos pestañas: **Modelos** y **Descargas** | Ctrl+2 |
| Dispositivos y aplicaciones | Permite o elimina apps de Portal, paúsalas y define su prioridad | Ctrl+3 |
| Dispositivos de este PC | Los portátiles y móviles emparejados con este PC (consulta la [sección 10](#10-dispositivos-de-este-pc)) | Ctrl+4 |
| Probar | Hazle una pregunta corta al modelo | Ctrl+5 |
| HomeLab | ¿Están en marcha mis servidores de casa? (consulta [HomeLab](#homelab-funcionan-mis-servicios-de-casa)) | |
| Aplicaciones | Busca y abre las apps complementarias de Portal que funcionan con el Host | |
| Configuración | Todo lo que se puede configurar | Ctrl+, |
| Acerca de | Versión, licencias y comentarios | F1 |

El menú de la app contiene Configuración, Métodos abreviados de teclado, Novedades y Acerca de.

**Pestaña Descargas.** Las descargas de modelos, tanto las que están en curso como las completadas o fallidas, están en la pestaña **Descargas** de la
página Modelos, así Inicio se centra en lo que se está ejecutando. Una insignia pequeña en la pestaña indica cuando hay algo en curso.

**Página Aplicaciones.** Muestra las apps complementarias de Portal instaladas en este PC, con un botón para abrir cada una, y te sugiere
las que aún no tienes. **Actualizar** vuelve a comprobarlo y **Restaurar sugerencias descartadas** recupera las sugerencias que
cerraste.

**Configuración** se abre en una página de inicio con tarjetas de estado en tiempo real y un cuadro de búsqueda, y luego una lista corta de temas: IA de este PC,
Velocidad y memoria, Modelos y almacenamiento, Otros dispositivos, Aspecto y estilo, Privacidad, Funciona con y Acceso de herramientas. Las opciones menos habituales
están en **Ajuste fino**, y cada tema tiene un botón **Restaurar valores predeterminados**. Los nombres antiguos que se usan en esta guía corresponden
a estos temas: Rendimiento está en Velocidad y memoria, Apariencia está en Aspecto y estilo, y General, Notificaciones
y Configuración del sistema se encuentran con el cuadro de búsqueda.

**Barra de actualización.** En la versión de la Store, una barra en la parte superior te avisa cuando Microsoft Store tiene una versión más nueva, con un
botón que abre la página en la Store. Ciérrala para ocultarla. La app no descarga ni instala nada por sí misma.

**Inicio** muestra si la IA está Listo, Respondiendo, Preparando el modelo, En reposo (el modelo se despierta cuando una aplicación
lo pide) o si todavía no tiene ningún modelo. **AHORA MISMO** muestra qué aplicación está recibiendo una respuesta y cuántas palabras
por segundo, aproximadamente. También muestra cuánta memoria y cuánta memoria de vídeo usa el modelo, y un botón **Cargar ahora** /
**Descargar de memoria**. **HOY** cuenta las solicitudes de cada aplicación. Una tarjeta de estado dice "Todo correcto" o lista lo que
necesita atención, cada punto con una solución con un solo clic, como Cargar el modelo, Reiniciar el motor, Comprobar archivos o Abrir la
configuración de rendimiento.

[screenshot: Página de Inicio mientras una aplicación está usando el modelo]

El icono de la bandeja abre una ventana emergente pequeña: modelo, memoria, última solicitud y cola, con **Abrir aplicación** y
**Descargar modelo**.

[screenshot: la ventana emergente de la bandeja]

Si el programa host no se está ejecutando, Inicio ofrece **Iniciar Portal AI Host**. Si se cerró de forma inesperada más de una vez, una
barra de **Modo seguro** indica que se ha iniciado con ajustes prudentes. Tus aplicaciones siguen funcionando; reinicia el PC si vuelve a
ocurrir.

---

## 4. Modelos

Un modelo es la IA que hace el trabajo. **Modelos** (Ctrl+2) lista los que tienes y los que puedes añadir.

### Modelo recomendado

La primera vez que se ejecuta y la página Inicio recomiendan "el mejor modelo para este PC", con un motivo claro, según tu memoria,
la memoria gráfica y el espacio libre en disco. Cuando haya uno mejor, una barra indicará **Hay un modelo mejor disponible**.
Tu modelo actual se queda hasta que el nuevo esté listo, y tú decides cuándo quitar el anterior.

### Descargar un modelo

1. Abre **Modelos**. Elige un modelo en **Modelos que puede añadir**.
2. Pulsa **Descargar**. Una barra muestra el progreso y el tiempo que queda.
3. Puedes **Pausar** y **Reanudar** cuando quieras. **Detener** descarta la parte que ya se haya descargado (después de una confirmación).
4. El host comprueba los archivos descargados antes de usarlos.
5. Cuando termine, pulsa **Usar este modelo**.

El progreso de cada descarga se muestra en la pestaña **Descargas** de la página Modelos. Las descargas se pueden reanudar después de reiniciar y se comprueban archivo por archivo. Una descarga necesita espacio libre suficiente en disco; si no lo hay,
la página indica cuánto falta y ofrece **Cambiar carpeta en Configuración**. El PC se mantiene despierto mientras hay una descarga en curso
(Configuración > Rendimiento, activada de forma predeterminada).

[screenshot: Página de Modelos con una descarga en curso]

Un modelo marcado como "Este puede ser demasiado grande para este PC" también se puede descargar, pero es posible que vaya lento o que no quepa.

### Detalles, comprobar archivos, descargar de nuevo, quitar

- **Detalles** muestra para qué sirve el modelo, qué conviene tener en cuenta, la memoria que necesita, su licencia, cuándo se usó por
  última vez y cuánto espacio ocupa.
- **Comprobar archivos** vuelve a comprobar un modelo del disco. Nunca borra nada. Un modelo dañado se marca como **Dañado**.
- **Descargar de nuevo** (para un modelo dañado) elimina la copia dañada y lo vuelve a descargar. No se borra nada más.
- **Quitar** elimina un modelo de este PC tras una confirmación que indica cuánto espacio libera. Si el modelo está en uso, el host
  primero lo libera de la memoria y pregunta qué quieres usar a continuación. Solo se eliminan los archivos que haya descargado el host.

### Añadir tu propio modelo

**Añadir modelo** te permite elegir un archivo `.gguf`. El host crea su propia copia en la carpeta de modelos. Tu archivo original
nunca se modifica ni se mueve. La fila se marca como **Añadido por usted**, y el host no puede estimar cuánta memoria necesita, así que
pruébalo y compruébalo. **Quitar** en ese modelo solo elimina la copia del host.

### Usar modelos que ya tienes en este PC (en su ubicación, solo lectura)

Portal AI Host también puede detectar modelos `.gguf` que ya tengas en otras aplicaciones sin copiarlos:

- **Comprobación automática al iniciar:** una comprobación rápida en segundo plano (hasta 3 segundos) busca en ubicaciones
  conocidas Ollama, LM Studio, la caché de Hugging Face, Jan, GPT4All, ComfyUI y cualquier carpeta que hayas añadido.
  Los modelos encontrados muestran una insignia de origen (por ejemplo, **De Ollama** o **De LM Studio**).
- **Buscar modelos:** en la página **Modelos**, escanea tus unidades en busca de archivos `.gguf` y `.safetensors` de al
  menos 100 MB (hasta 60 segundos, con una barra de progreso y un botón **Cancelar**). Se omiten Windows, Program Files,
  `$Recycle.Bin`, las carpetas del sistema y los marcadores de posición en la nube de OneDrive.
- **Elegir carpeta** y **Configuración > Modelos > Otras carpetas de modelos:** elige una carpeta para supervisar modelos,
  o consulta y quita las carpetas supervisadas en Configuración.
- **Solo lectura y en su ubicación:** los archivos detectados nunca se copian, mueven, renombran, modifican ni eliminan.
  Los formatos no compatibles (como `.safetensors` o archivos `.gguf` solo de difusión) aparecen atenuados con el motivo
  en un comentario emergente. Si un archivo desaparece del disco, se marca como **Faltante**; elegir **Quitar de la lista**
  solo olvida la ruta.
### LoRAs y los preajustes Rápido (Lightning)

- **Filtro de LoRAs:** en **Modelos**, elige la ficha de filtro **LoRAs** para ver adaptadores LoRA. Los archivos LoRA
  locales (`.safetensors`, `.ckpt`, `.pt`) que se encuentren en tus carpetas `loras` (Host `<models>\loras` y ComfyUI
  `models\loras`) se muestran en solo lectura y en su ubicación, sin copiar, mover ni modificar los archivos originales.
- **Coincidencia con el modelo base:** cada LoRA registra la familia de modelo base a la que va dirigido (por ejemplo
  `SDXL`, `Wan 2.1`, `Wan 2.2` o `Qwen-Image`). Las tareas de generación de imágenes y vídeo admiten hasta 8 LoRAs con una
  intensidad de `0.0` a `2.0` y bloquean los pares de modelo base que no coinciden con un error antes de ejecutarlos.
- **Preajuste Rápido (Lightning):** los modelos de imagen y vídeo compatibles muestran un interruptor **Rápido (Lightning)**
  en **Modelos**, y las tareas de imagen/vídeo aceptan `speed_preset: "fast_lightning"`. Usar `speed_preset: "fast_lightning"`
  fija los pasos y el CFG en los valores documentados del LoRA (4 pasos, CFG 1.0, muestreador `euler` para SDXL, Wan 2.1 y
  Wan 2.2; además Qwen-Image en las versiones Personal) y adjunta el LoRA Lightning correspondiente cuando se encuentra en
  tus carpetas `loras`.
- **Licencias de Store y Personal:** las entradas del catálogo sin fines comerciales o con una licencia poco clara, y sus
  preajustes (como Qwen-Image Lightning con la Qwen Research License), solo están disponibles en las versiones Personal y
  quedan excluidas del catálogo de la versión Store y de los preajustes Lightning; los archivos LoRA detectados localmente
  siguen visibles en solo lectura.

### Liberar espacio

**Liberar espacio** lista los restos que ha creado la propia aplicación: descargas sin terminar (ninguna se está reanudando), copias antiguas que quedan tras mover tus modelos y modelos que una comprobación ha encontrado dañados. Tú confirmas antes de que se elimine nada. Los modelos que usas y los archivos que has añadido tú no se listan nunca. Las descargas sin terminar que aún puedes reanudar se conservan una semana.

### Carpeta de modelos y mover tus modelos

**Configuración > Carpeta de modelos** define adónde van las descargas nuevas. Déjala vacía para usar la carpeta predeterminada; escribe una ruta completa, como `D:\Models`, y pulsa Enter. Los modelos que ya has descargado no se mueven ni se eliminan. Se quedan donde están y siguen apareciendo en la lista. Para moverlos, acepta **Mover mis modelos allí**. Se copian, se comprueban y solo entonces se eliminan las copias antiguas. El modelo en uso se descarga de la memoria mientras esto se ejecuta, y **Cancelar traslado** deja todo donde estaba.

### Presupuesto de memoria y barras

Las barras de **Presupuesto de memoria** de la página Modelos muestran la RAM y la memoria gráfica: cuánto usan los modelos cargados, cuánto se reserva mientras un modelo se carga y cuánto queda libre en relación con tus límites (consulta la [sección 7](#7-configuración-de-rendimiento)). Una carga que hiciera superar tu límite de memoria se rechaza con un motivo claro antes de que se detenga nada.

[screenshot: las barras de Presupuesto de memoria con dos modelos cargados]

### Ubicación: tarjeta gráfica, memoria o solo procesador

**Configuración > Rendimiento > Ejecutar en** (Automática, Tarjeta gráfica, Procesador) decide dónde se ejecuta un modelo. Un modelo que no cabe en la tarjeta gráfica se ejecuta en parte en el procesador (más despacio). Consulta también la ubicación por modelo en la [sección 11](#11-control-de-modelos-y-dos-modelos-a-la-vez), que incluye **Solo procesador**.

### Límites y gratis frente a de pago

- Todos los modelos de la lista son gratuitos para uso comercial (licencias Apache 2.0 o MIT); cada modelo muestra su propia licencia.
- Los modelos se descargan de las páginas de sus editores en Hugging Face. El host solo acepta una lista de modelos firmada y de confianza. Si no puede cargar esa lista, aparece un aviso con **Lista de modelos no disponible**; los modelos que ya estén en este PC siguen funcionando.

### Solución de problemas

- *No aparece ningún modelo para descargar:* comprueba tu conexión a internet y pulsa **Reintentar** en Inicio.
- *La descarga se detiene:* pulsa **Reanudar**; si el espacio libre escasea, libera espacio o cambia de carpeta.
- *El modelo «puede ser demasiado grande»:* elige uno más pequeño o baja la carga en Configuración > Rendimiento.

---

## 5. Aplicaciones y permisos

Abre **Dispositivos y aplicaciones** (Ctrl+3).

- **Esperando su respuesta:** una aplicación que ha pedido usar la IA aparece aquí y también como un aviso ("¿Dejar que Voice Portal use la IA en este
  PC?"). Elige **Permitir**, **No permitir** o **Decidir más tarde**. El aviso indica si la aplicación es una Aplicación Portal verificada,
  una aplicación instalada que no es una aplicación de Portal o si no está verificada (en ese caso te dice desde dónde se ejecuta; permíteselo solo si
  tú mismo la has iniciado).
- **Aplicaciones que pueden usar su host de IA:** cada aplicación permitida muestra las solicitudes de hoy y cuándo se usó por última vez.
  - **Pausar** rechaza las solicitudes nuevas hasta que la reanudes; la aplicación conserva su acceso.
  - **Prioridad** (Alta, Normal, Baja) decide cuál va primero cuando varias aplicaciones piden a la vez. Las solicitudes interactivas van
    delante del trabajo por lotes, y una solicitud que lleva mucho tiempo esperando sube posiciones, para que una aplicación de prioridad baja
    nunca se quede sin recursos.
  - **Quitar acceso** deja de funcionar la aplicación hasta que vuelvas a permitirlo. **Deshacer** aparece durante un momento.

Las aplicaciones tienen que pedir permiso antes de poder usar el host. El host solo escucha en este PC, salvo que actives el uso compartido con otros
dispositivos (sección 9).

[screenshot: Página de Dispositivos y aplicaciones con una aplicación en espera y otra permitida]

Desarrolladores: el host ofrece una API local compatible con OpenAI en `http://127.0.0.1:41870` (completions de chat con streaming,
embeddings, lista de modelos). Consulta `api-v1.md`.

**Dónde se guarda:** las aplicaciones permitidas y sus tokens se guardan en la carpeta de datos del host, protegida para tu usuario de Windows.
Si quitas el acceso a una aplicación, se elimina su token.

### Acceso de herramientas

El acceso de herramientas permite que un script, un editor o un programa de línea de comandos de este PC use la IA aquí sin pasar por una aplicación.
Viene desactivado de forma predeterminada. Abre **Configuración > Acceso de herramientas**, actívalo y elige **Crear token**. Revisa el nombre y los
límites (lo que el token puede hacer y, si quieres, cuándo deja de funcionar) y créalo. El token se muestra una sola vez, así que cópialo en la
herramienta. Los tokens funcionan solo en este PC, nunca desde otros dispositivos. **Revocar** detiene la herramienta al instante; el token sigue en la
lista, atenuado.

### Funciona con

Funciona con permite que esta aplicación use los modelos de otras aplicaciones que ya se ejecutan en este PC, como Ollama, LM Studio o Jan. Viene desactivado de serie. Abre **Configuración > Funciona con**, activa **Usar aplicaciones que ya tengo** y elige **Buscar de nuevo** para ver cuáles de estas aplicaciones están en ejecución. Elige **Añadir** junto a las que quieras, o **Añadir manualmente** para escribir una dirección como 127.0.0.1:8080. Estas aplicaciones funcionan a través de la dirección que publican en este PC, y solo se aceptan direcciones de este PC. Si una aplicación te pide una clave de API, pégala una vez: se queda en este PC, protegida para tu cuenta de Windows, y no vuelve a mostrarse nunca. Cada aplicación indica si está en ejecución y cuántos modelos tiene, y lo que puede hacer cada modelo se describe con palabras; cuando la aplicación no lo indica, aparece «No indicado por esta aplicación», y puedes marcar tú la capacidad si sabes que el modelo la tiene. Después abre **Dispositivos y aplicaciones** y activa **Usar modelos de aplicaciones que ejecutas, como Ollama** en cada aplicación que permitas; viene desactivado de serie. **Quitar** solo elimina la conexión, y no se borra nada de la otra aplicación. Esta aplicación no está afiliada a ninguna de estas; sus nombres se usan únicamente para indicar cuáles puede usar.

### Editores y aplicaciones de chat (MCP), solo en la versión personal

La versión personal incluye un pequeño programa, `portal-ai-host-mcp.exe`, que permite que los editores y las aplicaciones de chat compatibles con MCP usen los modelos de este PC. Abre **Configuración > Acceso de herramientas**. En la tarjeta **Editores y aplicaciones de chat (MCP)**, elige **Crear token para MCP** (marca chat y embeddings, y puedes revisarlo antes de que se cree el token) y después elige **Copiar configuración** y pega el texto en los ajustes MCP de la aplicación. Pon tu token donde el texto dice «pega aquí tu token de herramientas»: el texto copiado nunca contiene un token. La tarjeta muestra dónde está el programa; si no está junto a la aplicación, se incluye con la versión personal. El programa solo accede a este PC, y **Revocar** en Acceso de herramientas lo detiene al instante.

---

## 6. Probar

**Probar** (Ctrl+4) comprueba que el modelo funciona. Escribe una pregunta breve y pulsa **Preguntar** (o Ctrl+Enter). **Detener** termina la
respuesta y **Borrar** vacía la página. Se te ofrecen preguntas sugeridas. Muestra cuánto tardaron en llegar las primeras palabras y la velocidad en
tokens por segundo. Nada de lo que escribas aquí se guarda.

[screenshot: Probar con una respuesta y la línea de tiempos]

---

## 7. Configuración de rendimiento

**Configuración > Rendimiento** evita que la IA ralentice tu PC. Los cambios se aplican al instante; un modelo que ya no
cabe se vuelve a cargar con los nuevos límites o se descarga (sigue estando en el disco). **Restablecer valores
predeterminados** deja la sección como estaba.

| Configuración | Qué hace | Predeterminado |
|---|---|---|
| Rendimiento | Un preajuste: **Silencioso** (unos la mitad de velocidad, el PC sigue respondiendo bien), **Equilibrado** (buena velocidad, tus programas van primero), **Rápido** (las respuestas más rápidas, otros programas pueden ir más lentos), **Personalizado** | Equilibrado |
| Memoria máxima para la IA | La IA nunca usa más memoria que esta | El 80 % de la memoria del PC |
| Dejar siempre libre | Memoria que se mantiene libre para tus otros programas | Lo fija el preajuste |
| Ejecutar en | **Automática** (tarjeta gráfica cuando aporta algo), **Tarjeta gráfica** (lo más rápido, si el modelo cabe), **Procesador** (más lento, deja la tarjeta gráfica libre para los juegos) | Automática |
| Memoria gráfica para la IA | Un límite de la memoria gráfica que la IA puede usar | Lo fija el preajuste |
| Núcleos del procesador | Menos núcleos mantienen tu PC ágil | Lo fija el preajuste |
| Prioridad | **Baja** (tu trabajo primero) o **Normal** | Baja |
| Uso máximo del procesador | Un tope al uso del procesador | Sin límite (100 %) |
| Reducir la carga cuando | La IA funciona con la prioridad más baja y usa como mucho la mitad de tu procesador, y vuelve a lo normal cuando termina. Elige cualquiera de estas opciones: hay un juego o un programa a pantalla completa en ejecución, el PC funciona con batería, una app de Portal está ocupada con tareas en directo, como el dictado | Programa a pantalla completa, batería y app ocupada están activadas |

**Programación de lotes en segundo plano** (en el tema Velocidad y memoria) controla el trabajo en segundo plano que va en
cola: paúsalo mientras el PC funciona con batería, paúsalo mientras se ejecuta un juego o un trabajo gráfico intenso y, si
quieres, ejecútalo solo por la noche entre horas que elijas. El chat interactivo, el dictado y las apps que estás usando
nunca esperan a esto. Los trabajos de imagen y vídeo que se estaban ejecutando cuando se reinició el Host continúan
después.

En **Liberar memoria cuando esté inactivo**, dentro de **Configuración > General**, eliges **Mantener el modelo cargado**,
**Tras 5 minutos** o **Tras 10 minutos** (10 minutos de forma predeterminada, 5 con batería). El modelo se vuelve a cargar
la próxima vez que una app lo pida. Mantenerlo cargado responde más rápido, pero usa memoria todo el tiempo.

Los avisos del control deslizante indican si la memoria elegida hace que un modelo quepa del todo en la tarjeta gráfica,
en parte en el procesador o solo en el procesador, y te ofrecen un modelo más pequeño cuando el actual ya no cabe.

[screenshot: Configuración > Rendimiento]

**Solución de problemas:** si las respuestas van lentas en un PC con tarjeta gráfica, suele significar que el modelo solo cabe en parte en la tarjeta gráfica. Elige un
modelo más pequeño o aumenta la Memoria gráfica para la IA. Si el PC se va a tirones mientras lo usas, elige Silencioso o baja el Uso máximo del procesador.

---

## 8. Notificaciones

**Configuración > Notificaciones** controla los mensajes breves de Windows que aparecen cuando algo te necesita y la ventana está cerrada. Se mantienen en silencio mientras hay un programa a pantalla completa delante, y nunca se repiten más de una vez cada pocos minutos.

| Interruptor | Significado |
|---|---|
| Una descarga de modelo termina o falla | Activada de forma predeterminada |
| Una aplicación pide aprobación | Activada de forma predeterminada |
| El motor de IA se detiene o falla una comprobación | Activada de forma predeterminada |
| Un dispositivo se vincula o se conecta desde fuera | Activada de forma predeterminada (las alertas de [la sección 10](#10-dispositivos-de-este-pc)) |

Cada una se puede desactivar por separado. **Restablecer valores predeterminados**, en la misma página, las devuelve a su estado inicial.

---

## 9. Permitir que otros dispositivos usen la IA de este PC

**Configuración > Otros dispositivos.** Viene desactivado de serie. Cuando está activado, tu propio portátil u otro PC de tu red doméstica puede solicitar usar la IA de este PC. Primero hay que vincular el dispositivo con un código, y cada aplicación que haya en él seguirá necesitando tu aprobación.

### Vincular un dispositivo

1. Activa **Permitir que otros dispositivos usen la IA de este PC**. Windows puede pedirte que允许 una regla de red.
2. Pulsa **Vincular un dispositivo**. Aparecen un código y un código QR, y **Copiar enlace** copia un enlace de vinculación.
3. En el otro dispositivo, abre su app Portal (o Portal AI Host en modo cliente, [sección 12](#12-usar-tu-pc-de-casa-desde-un-portátil-modo-cliente)), elige conectar con un PC y después escanea el código, escríbelo o pega el enlace.
4. Antes de enviar nada, comprueba que está hablando con este PC; después muestra el nombre del PC y una huella para que lo confirmes.

El código sirve una sola vez, durante 5 minutos y para un solo dispositivo. Los intentos fallidos lo gastan; crea uno nuevo con **Vincular un dispositivo**. **Cancelar vinculación** lo termina.

[screenshot: el código de vinculación y el código QR]

### Dispositivos vinculados

Cada dispositivo vinculado aparece en la lista con la hora de su último uso y un botón **Quitar**. Al quitar un dispositivo se le corta el acceso al instante y se cancelan sus peticiones en curso. Para volver, tiene que vincularse de nuevo. Se pueden vincular como máximo **16** dispositivos.

### Otras opciones de esta tarjeta

- **Acceder también a este PC fuera de casa** (el relay), consulta la [sección 13](#13-fuera-de-casa-el-relay-y-la-clave-de-acceso-del-relay). Predeterminado: activado en cuanto activas otros dispositivos.
- **Clave de acceso del relay**, consulta la sección 13. Predeterminado: desactivado.
- **Los dispositivos pueden reemplazar modelos**, consulta la [sección 11](#11-control-de-modelos-y-dos-modelos-a-la-vez). Predeterminado: desactivado.

**Lo que cruza la red:** las peticiones y las respuestas viajan cifradas entre tus propios dispositivos. La conexión por la red doméstica usa un certificado que el dispositivo fijó al vincularse. Nada va a ningún servidor nuestro salvo, opcionalmente, el relay ciego (sección 13).

**Solución de problemas:** *Un dispositivo no encuentra este PC:* comprueba que ambos están en la misma red, que este PC no está en reposo y que el host se está ejecutando. *El código «no es correcto» o «se ha agotado»:* crea uno nuevo. *«No estás en tu red doméstica»:* vincúlalo una vez en casa primero.

---

## 10. Dispositivos de este PC

La página **Dispositivos de este PC** muestra una tarjeta por cada portátil vinculado. Es el lugar para ver qué está
haciendo cada portátil y para limitarlo.

[screenshot: Dispositivos de este PC con dos tarjetas de dispositivo]

### Qué muestra una tarjeta

- El estado (En línea, Inactivo, Sin conexión), la ruta (Red doméstica o Relay (fuera de casa)) y la última vez que se vio.
- Lo que está ejecutando ahora y lo que tiene en espera.
- Las solicitudes y los tokens de hoy, con una barra de 7 días, por aplicación.
- El modelo en uso, quién lo cargó y la velocidad en tokens por segundo y el tiempo hasta el primer byte.

### Controles

| Control | Qué hace |
|---|---|
| Pausar / Reanudar | Pausa todo el dispositivo, o una de sus aplicaciones. El portátil recibe una respuesta clara de "en pausa" y usa su propia alternativa, si has configurado una. |
| Renombrar | Cambia el nombre que se muestra para el dispositivo |
| Límites | Prioridad, límites diarios, horas de silencio y modelos permitidos (más abajo) |
| Control de modelos (interruptor) | Permite que este dispositivo cargue y descargue modelos. Consulta la [sección 11](#11-control-de-modelos-y-dos-modelos-a-la-vez) |
| Retirar | Descarga el modelo que cargó este dispositivo. Vuelve la elección propia de Este PC. No se toca ningún archivo de modelo. |
| Olvidar | Elimina el dispositivo. Su acceso se detiene al instante y se borra su historial de uso. Los modelos no se tocan. |

**Límites** (debajo del botón **Límites** de la tarjeta y, después, **Guardar**):

- **Misma prioridad que las aplicaciones de este PC.** Desactivado (predeterminado): las aplicaciones propias de Este PC van primero. Activado: el dispositivo espera en la misma cola.
- **Solicitudes por día** y **Tokens por día.** Predeterminado: sin límite. Cuando se agotan, se le indica al dispositivo que vuelva
  después de la medianoche según Este PC.
- **Horas de silencio**, con **Desde** y **Hasta** (la hora de Este PC). El dispositivo no recibe respuestas entre esas horas. Predeterminado: Desactivado.
- **Modelos que puede usar este dispositivo.** Predeterminado: todos los modelos.

### Modo juego

En la parte superior de la página. **Predeterminado: Desactivado.** Cuando está activado, se les indica a las llamadas de
otros dispositivos que Este PC está ocupado mientras juegas, así los juegos se quedan con la tarjeta gráfica. Este PC
cuenta como "juego" cuando Windows informa de un juego a pantalla completa, o cuando otro programa mantiene ocupado el
motor 3D de la tarjeta gráfica al 40 % o más durante unos 10 segundos, así que también cuentan los juegos en ventana o en
ventana sin bordes. Deja de contar unos 30 segundos después de que termine la carga. Si los contadores gráficos no están
disponibles en tu PC, solo se usa la comprobación de pantalla completa. Entonces el portátil recurre a su alternativa tal
como está configurado en sus propios ajustes.

### Alertas

Aparece una notificación de Windows cuando un dispositivo nuevo se vincula y cuando un dispositivo se conecta a través del
relay desde fuera. Desactívalas en **Configuración > Notificaciones > Un dispositivo se vincula o se conecta desde fuera**.

### Datos

Las cifras de uso son solo recuentos (solicitudes y tokens por aplicación y por día, con 7 días de historial). No se guarda ningún texto de las preguntas ni de las respuestas.
**Olvidar** elimina el archivo de uso de ese dispositivo y nada más.

---

## 11. Control de modelos y dos modelos a la vez

De forma predeterminada, un portátil emparejado usa el modelo que tenga cargado Este PC. Puedes darle más a un dispositivo.

### Control de modelos

**Configuración > Otros dispositivos**, en la fila del dispositivo: **Control de modelos** (de forma predeterminada: desactivado). Si lo activas, el portátil puede:
- cargar y descargar los modelos instalados en Este PC,
- elegir dónde se ejecuta un modelo (Automática, Tarjeta gráfica, Memoria del sistema o Solo procesador),
- elegir cuál de los modelos de Este PC usa cada una de sus propias aplicaciones.

Nunca puede descargar, quitar, comprobar ni importar modelos, cambiar la configuración ni tocar tus archivos, con o sin el permiso.
Si lo desactivas, la siguiente llamada del dispositivo se rechazará. Quitar el dispositivo elimina el permiso, y volver a emparejarlo no lo
restaura.

Este PC muestra quién ha cargado qué: "Cargado por <device>: <model> (tarjeta gráfica)". **Retirar** (en la tarjeta y en Configuración)
descarga el modelo que cargó un dispositivo. La elección propia de Este PC vuelve y se carga en la siguiente solicitud.

### Dos modelos a la vez

Con Control de modelos, un portátil puede mantener un segundo modelo cargado en Este PC; por ejemplo, uno en la tarjeta gráfica y otro en
la memoria del sistema.
- Tu modelo se queda en la primera ranura. El modelo del dispositivo va a la segunda, así que nunca desplaza tu
  modelo solo para cargar el suyo.
- Cada ranura tiene su propia cola, así que dos modelos pueden responder a la vez. Una solicitud que nombre al segundo modelo va a él;
  cualquier otra va al tuyo.
- Antes de cargar, el host cuenta lo que ya usa la otra ranura y lo suma a tus límites. Si un segundo modelo no cabe,
  se rechaza ("no hay memoria suficiente"). Nada se detiene en silencio.
- Tus elecciones siempre ganan. Si eliges otro modelo, descargas uno o tu propio modelo necesita la memoria, se detiene el modelo del
  dispositivo y se le avisa.
- El segundo modelo de un dispositivo nunca se mantiene cargado para siempre; se descarga como cualquier otro cuando está inactivo.
- **Solo procesador** ejecuta un modelo sin capas gráficas, usando aproximadamente la mitad del procesador; por ejemplo, un modelo auxiliar en
  el procesador mientras otro usa la tarjeta gráfica.

[screenshot: Página Modelos con dos modelos cargados por distintos propietarios]

### Los dispositivos pueden reemplazar modelos

**Configuración > Otros dispositivos > Los dispositivos pueden reemplazar modelos** (de forma predeterminada: desactivado). Desactivado: un dispositivo no puede descargar un modelo que estén usando tus
propias aplicaciones. Activado: sí puede, y tus aplicaciones vuelven a cargar su modelo en la siguiente solicitud. Con dos dispositivos, el primero que carga
conserva su modelo.

---

## 12. Usar tu PC de casa desde un portátil (modo cliente)

El modo cliente hace que Portal AI Host, en un portátil, use la IA de otro de tus PC en lugar de ejecutar un modelo por sí mismo. Las aplicaciones del portátil funcionan como siempre.

### Configuración inicial

1. En el PC de casa, activa **Permitir que otros dispositivos usen la IA de este PC** y pulsa **Vincular un dispositivo** ([sección 9](#9-permitir-que-otros-dispositivos-usen-la-ia-de-este-pc)). Pulsa **Copiar enlace** y envía el enlace al portátil.
2. En el portátil, abre **Configuración > PC de casa** (o elige **Usar mi PC de casa** en la ventana de bienvenida).
3. En **Dónde se ejecuta la IA**, elige **Usar mi PC de casa**. Se abre una ventana de **Usar mi PC de casa**. Pega el enlace con **Pegar enlace**, pulsa **Siguiente**, comprueba el nombre y la huella del PC y, después, **Emparejar**. Pon nombre al portátil.
4. Ahora Inicio muestra el nombre del PC y un estado: **Conectado: red doméstica**, **Conectado: a través del relay**, **Conectando...** o **No accesible**.

[screenshot: la ventana de vinculación en el portátil]

### Configuración (Configuración > PC de casa)

| Ajuste | Opciones | Predeterminado |
|---|---|---|
| Dónde se ejecuta la IA | Este PC / Usar mi PC de casa | Este PC |
| Si el PC de casa no es accesible | **Ninguno** (las aplicaciones usan su propia IA integrada) / **Usar el modelo de este portátil** (se carga a demanda) | Ninguno |
| Conexión fuera de casa | **Automática** / **Manual** (entonces un interruptor **Usar relay** se aplica solo a esta sesión y se restablece al cerrar la aplicación) | Automática |

- La primera vez que no se pueda acceder al PC de casa, se te pregunta una sola vez qué hacer; puedes cambiarlo aquí en cualquier momento.
- **Vincular PC** vuelve a vincular; **Desvincular** olvida el PC (los modelos y las descargas se quedan como están); **Cambiar PC** (en Inicio) abre estos ajustes; **Ejecutar IA aquí** (en Inicio) sale del modo cliente y mantiene la vinculación guardada.
- Con Control de modelos concedido por el PC de casa, aparece **Modelos en <nombre del PC>** con los botones Cargar, Descargar de memoria y de ubicación, además de **Modelo del PC para cada aplicación**. Sin él, la página dice "Pide al propietario de <nombre del PC> que active Control de modelos para este portátil".
- Un portátil en modo cliente no acepta conexiones de otros dispositivos y no puede servir de salto hacia tu PC de casa.

### Qué pasa con los modelos propios de este portátil

Al entrar en el modo cliente, el modelo cargado en el portátil se descarga de memoria para liberar espacio. Los archivos de modelos, las descargas y la carpeta de modelos no se tocan. Al salir, el modelo se vuelve a cargar cuando se pida.

### Solución de problemas

- **No accesible:** comprueba que el PC de casa esté encendido y en la misma red, o activa el relé.
- **"Este portátil se quitó del PC":** el PC de casa lo ha quitado. Elige **Vincular de nuevo**.
- **"Cambió la identidad de <PC>":** el certificado del PC ya no coincide con lo que guardó el portátil. Si no esperabas
  esto, no vuelvas a emparejar. Si lo esperabas, desvincula y vuelve a emparejar.
- **Si el emparejamiento desde fuera falla:** empareja una vez en casa primero; el enlace de emparejamiento debe apuntar a una dirección de tu red de casa.
- **En pausa, horas de silencio, un juego en ejecución o un límite diario agotado:** el PC le explica al portátil el motivo; el portátil usa su alternativa.

**Dónde se guarda:** el portátil guarda su emparejamiento en la carpeta de datos del host, dentro de `client\`. La clave del dispositivo y los tokens
están protegidos para tu usuario de Windows. **Desvincular** los elimina. Las copias de seguridad de la carpeta no se pueden restaurar en otro usuario de Windows.

---

## 13. Fuera de casa: el relay y la clave de acceso del relay

El relay permite que un dispositivo emparejado alcance tu PC desde cualquier lugar. **Configuración > Otros dispositivos > Acceder a este PC también fuera de
casa.**

- Tu PC se conecta a un pequeño servicio de relay. El relay solo transmite bytes cifrados que no puede leer, y no guarda
  ningún contenido. Cada dispositivo sigue teniendo que estar emparejado y firma cada solicitud.
- La línea de estado indica **Accesible fuera de casa**, **Solo red doméstica**, **Conectando con el relay...** o **No se puede conectar
  con el relay**.
- Funciona por el puerto web habitual, así que la mayoría de las redes de oficina lo permiten.
- **Dispositivos de la empresa:** el contenido del trabajo irá a tu PC personal. Consulta primero las normas de tu empleador.

### Clave de acceso del relay

**Configuración > Otros dispositivos > Clave de acceso del relay** (de forma predeterminada: desactivado). Cuando está activada, solo los dispositivos emparejados con la clave del código de emparejamiento pueden alcanzar este PC a través del relay, con lo que se evita que desconocidos gasten las plazas de relay de tu PC.

- Actívala **antes de emparejar**. Los dispositivos emparejados antes deberán emparejarse de nuevo para usar el relay (la red doméstica sigue funcionando).
- **Nueva clave** crea una clave nueva tras una confirmación. Todos los dispositivos emparejados deberán emparejarse de nuevo para usar el relay; en casa no
  cambia nada. Quitar un dispositivo no cambia la clave, así que usa **Nueva clave** después de quitar un dispositivo en el que no confíes.
- Si no se puede usar el archivo de clave, el relay se queda desactivado en lugar de abierto, y la red doméstica sigue funcionando. Un archivo de clave dañado
  se aparta con un nombre `.bad` y nunca se sobrescribe.
- Si el interruptor no se queda activado, puede que el servicio de relay necesite una actualización por su parte. Vuelve a desactivar el interruptor.

**Límites:** el relay limita la velocidad y la cantidad de datos que puede enviar un dispositivo, para que uno solo no sature el servicio. El uso normal
está muy por debajo de esos límites.

---

## 14. Privacidad e informes de errores

- **Sin analíticas ni seguimiento de uso.** Solo un informe de errores puede salir de tu PC, y solo si lo dejas activado.
- **Tu texto se queda en tus equipos.** Las preguntas y las respuestas nunca se guardan ni se registran en el host. Los registros
  solo guardan recuentos, tiempos y estados.
- **Los informes de errores están activados de forma predeterminada y puedes desactivarlos.** Si la ventana o el host en segundo
  plano se bloquea, un informe breve nos ayuda a arreglarlo. Desactívalo cuando quieras en **Configuración > Privacidad >
  Enviar informes de errores**; se detiene al instante. La ventana de bienvenida ofrece la misma opción, marcada de forma
  predeterminada, antes de que se envíe nada.
  - **Se envía:** el tipo de error y dónde se produjo (nombres de funciones y de módulos), las versiones de la app y de Windows,
    si es una compilación de la Store y si vino de la ventana o del host.
  - **Nunca se envía:** preguntas o respuestas, nada de lo que escribas, nombres de archivos o rutas de carpetas, el nombre del
    equipo o del usuario, qué apps usan el host ni tu dirección IP. El texto del error se descarta.
  - **Se conserva 90 días** y después se elimina.
  - **Qué se envía** (Configuración > Privacidad) abre la página de privacidad.
- **Todo se cifra** cuando sale de este PC hacia otro de tus dispositivos.
- **Política de privacidad:** Acerca de > **Política de privacidad**.
- ¿Dudas o una solicitud para eliminar un informe? mindthaapp@gmail.com.

[screenshot: Configuración > Privacidad con el interruptor de informes de errores]

---

## 15. Dónde se guardan tus datos, copia de seguridad y eliminación

Todo está en la carpeta de datos de la propia aplicación. **Acerca de > Abrir carpeta de datos** te la abre.

| Qué | Dónde (dentro de la carpeta de datos) | ¿Copia de seguridad? |
|---|---|---|
| Modelos descargados | `models\` o `Portal AI Host Models\` dentro de la carpeta que elegiste en Configuración | Opcional. Se pueden descargar de nuevo. Ocupan mucho. |
| Configuración | `settings.json` | Sí |
| Aplicaciones permitidas y sus tokens | El almacén de aplicaciones del host | No son portátiles (están protegidas para tu usuario de Windows) |
| Dispositivos vinculados, límites y estadísticas de uso | El almacén de dispositivos del host y un archivo pequeño de estadísticas por dispositivo | No son portátiles |
| Vinculación del portátil (modo cliente) | `client\` | No es portátil. Vincula de nuevo en un PC nuevo. |
| Registros | `logs\` (rotativos, con un límite de 10 MB) | No |
| Archivo de detección para aplicaciones | `discovery\host.json` | No |

**Copia de seguridad:** cierra Portal AI Host y después copia la carpeta de datos. La configuración y los modelos se pueden restaurar volviendo a copiarlos. Los permisos de las aplicaciones, las vinculaciones de dispositivos y los tokens están protegidos para tu usuario de Windows y tu PC, así que en un PC nuevo tendrás que permitir las aplicaciones y volver a vincular los dispositivos.

**Quitar:**
- *Un modelo:* **Modelos > Quitar**. Solo se eliminan los archivos que haya descargado el host.
- *Restos:* **Modelos > Liberar espacio**.
- *Un dispositivo:* **Olvidar** (Dispositivos de este PC) o **Quitar** (Configuración).
- *El acceso de una aplicación:* **Quitar acceso** (Dispositivos y aplicaciones).
- *Todo:* desinstala la aplicación. La carpeta de modelos personalizada que elegiste se queda donde está; borra tú su carpeta `Portal AI Host Models`
  si quieres quitarla.

La aplicación nunca borra nada que no haya creado ella misma, nunca sobrescribe tus archivos y un modelo que añadiste tú solo se elimina como copia del host (tu archivo original queda intacto).

---

## HomeLab: ¿funcionan mis servicios de casa?

La pestaña HomeLab es un panel de estado de solo lectura para los servidores y dispositivos que tienes en casa, como un servidor multimedia o un NAS. Solo comprueba si cada uno responde. Nunca inicia, detiene ni modifica nada en ellos.

- **Añadir servicio** pide un nombre, un grupo opcional, el tipo de comprobación y la dirección. Una comprobación de página web necesita una dirección http:// o https://. Una comprobación de puerto necesita un puerto. Una comprobación de ping recurre al puerto si el ping está bloqueado.
- Cada tarjeta muestra un punto y una palabra (Activo, Lento, No responde, En pausa, Aún sin comprobar). Pasa el cursor por encima de una tarjeta para ver el tiempo de respuesta y cuándo estuvo activa por última vez. Pulsa Enter en una tarjeta para editarla, Delete para quitarla (te lo pregunta antes) y Alt+Up y Alt+Down para moverla.
- Los servicios se comprueban más o menos una vez al minuto, unos cuantos a la vez, con un tiempo de espera de 5 segundos. Un servicio pasa a "No responde" tras dos comprobaciones fallidas seguidas. Recibes una notificación por cada caída, y las comprobaciones se pausan mientras se ejecuta un juego o una aplicación a pantalla completa.
- De forma predeterminada, solo se aceptan direcciones de tu red doméstica. Para una dirección pública, marca "Esta dirección está fuera de mi casa".
- La lista se guarda en homelab.json en la carpeta de datos del host. Nunca contiene contraseñas ni tokens; si un archivo las incluye, no se lee y la pestaña lo indica.

## 16. Métodos abreviados de teclado

| Teclas | Acción |
|---|---|
| Ctrl+1 | Inicio |
| Ctrl+2 | Modelos |
| Ctrl+3 | Dispositivos y aplicaciones |
| Ctrl+4 | Dispositivos de este PC |
| Ctrl+5 | Probar |
| Ctrl+, | Configuración |
| F1 | Acerca de |
| Ctrl+Enter | Preguntar, en Probar |
| Esc | Cerrar Novedades o un cuadro de diálogo |

La lista también está en el menú de la aplicación > **Métodos abreviados de teclado**.

Apariencia: **Configuración > Apariencia** ofrece Tema (de forma predeterminada, la configuración de Windows), Material de la ventana (Mica), Esquinas
(Redondeado), Densidad (Estándar), Tamaño del texto (Normal) y Animaciones (Seguir Windows). El contraste alto de Windows siempre usa colores
sólidos del sistema.

---

## 17. Solución de problemas y preguntas frecuentes

**El host dice que no se está ejecutando.** Pulsa **Iniciar Portal AI Host** en Inicio. Si no se puede iniciar, reinicia el PC; si eso
no funciona, reinstálalo desde la Microsoft Store.

**"Otro usuario de Windows en este PC ya está ejecutando Portal AI Host."** Pide a ese usuario que lo cierre o inicia sesión con su cuenta.

**Las respuestas son lentas.** Consulta la sección 7. Un modelo demasiado grande para tu memoria gráfica se ejecuta en parte en el procesador.

**Una aplicación dice que no hay ninguna IA disponible.** Comprueba que la aplicación está permitida (Dispositivos y aplicaciones), que no está en pausa y que hay un modelo
instalado y que no es demasiado grande para el PC.

**La primera respuesta es lenta y las siguientes son rápidas.** El modelo estaba en reposo. Se carga en la primera solicitud. Elige **Conservar el
modelo cargado** en Configuración > General para evitarlo.

**¿Se envían mis datos a ningún sitio?** No. Las instrucciones y las respuestas se quedan en tus dispositivos. Solo los informes de errores pueden salir (sección 14), y
puedes desactivarlos.

**¿Puedo usarlo sin internet?** Sí, una vez que hayas descargado un modelo.

**¿Cuesta dinero?** No.

**¿Qué modelo debo elegir?** El recomendado. Elige uno más pequeño si tu PC va lento, o uno más grande si quieres
respuestas mejores y tienes memoria de sobra.

**¿La descarga se ha quedado bloqueada en "Comprobando la descarga"?** Espera. Los archivos grandes tardan un minuto en comprobarse.

**El emparejamiento dice "demasiados dispositivos".** El límite es de 16 dispositivos. Quita uno.

**¿Dónde está el icono de la bandeja?** Haz clic en la flecha que está junto al reloj para mostrar los iconos ocultos.

Si sigues bloqueado, usa **Acerca de > Copiar versión** y escribe a mindthaapp@gmail.com, pegando la versión en el
mensaje.

---

## 18. Más adelante

Están previstas, pero aún no están en la app.

- **Categorías de modelos en la página Modelos:** agrupadas por tarea (chat y redacción, programación, razonamiento, visión, embeddings, voz) con filtros y búsqueda.
- **Elegir qué modelo responde**, y modelos que se piden ayuda entre sí, en AI Portal.
- **Versión para macOS.**

---

## 19. Soporte

- **Comentarios e ideas:** Acerca de > **Enviar comentarios o sugerir una idea**.
- **Consultas sobre soporte y privacidad:** mindthaapp@gmail.com.
- **Versión:** Acerca de la muestra, y **Copiar versión** la copia al portapapeles para incluirla en tu mensaje.
- **Licencias:** Portal AI Host incluye llama.cpp (licencia MIT), que ejecuta los modelos en tu PC. Los modelos se descargan
  bajo sus propias licencias (Apache 2.0 o MIT). Consulta Acerca de.

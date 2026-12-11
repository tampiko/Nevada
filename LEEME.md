# Nevada ❄

Nieve sobre tu escritorio de Windows:

- Los copos (y de vez en cuando un copo grande con forma de estrella) caen con viento y ráfagas que cambian solas.
- La nieve se acumula encima de las ventanas, solo en la parte que se ve, y nunca debajo de otra ventana.
- **Si mueves, cierras, minimizas o maximizas una ventana, su nieve se cae** en terrones que siguen la inercia del movimiento y se juntan sobre la barra de tareas.
- Sobre la barra de tareas se arman solos **muñecos de nieve** (máximo 3). Se quedan un tiempo aleatorio, les salen patitas y se van caminando con pausas, a veces se dan la vuelta y dejan huellas. Pueden cruzar de un monitor al otro.
- Cuando hay mucha nieve en el suelo, al rato (a un tiempo aleatorio) **pasa una barredora** que recorre **todos los monitores**: entra por el lado del monitor con más nieve y cruza hasta salir por el otro extremo con su torreta parpadeando y se lleva la nieve. Los muñecos que están en su camino **salen corriendo** con los brazos arriba y volteando a verla; los que apenas eran un montoncito se los lleva.
- **Arrastrar muñecos:** pon el cursor sobre un muñeco (aparece la manita), agárralo y llévalo a otro lado o a otro monitor. Cuelga de la cabeza, patalea, y al soltarlo cae a la nieve. Fuera de los muñecos, los clics siguen pasando a tus ventanas como siempre.
- **Gatos:** cuando el borde de una ventana tiene mucha nieve, a veces llega el gato negro, se sube por una orilla y la va tirando a manotazos (como los vasos) hasta el otro lado. En ventanas anchas a veces llega también su amigo **naranja con blanco**, que es más loco: más rápido, manotazos más fuertes, ataques de *zoomies* (corre de un lado a otro pateando nieve), se agazapa moviendo las pompas y salta, y brinca sobre su amigo. Si mueves la ventana, se asustan y se van. Menú: *Llamar a los gatos*.
- **Changos:** de vez en cuando cruza una tropa de 1 a 3 changos colgados del borde de arriba de la pantalla, de mano en mano, de un extremo de los monitores al otro. A veces se detienen, te voltean a ver y se rascan la cabeza. Del 15 de noviembre al 6 de enero traen **suéter rojo y gorrito de Santa**. Menú: *Llamar a los changos*.
- **Ovni de las horas dobles:** cuando el reloj marca una hora doble (00:00, 01:01 … 11:11, 12:12 … 23:23, en reloj de 24 horas), un ovni con un marcianito en la cúpula cruza volando todos los monitores de un lado al otro en unos 2 segundos. Pasa una sola vez por hora doble. Para verlo sin esperar: menú *Mandar el ovni ahora*. Se apaga en Configuración.
- **Quemar ventanas:** al cerrar una ventana, se incendia de forma irregular, con la orilla brillando, chispas, humo y ceniza que cae sobre la nieve. Estilos: Fuego clásico, Fuego mágico, Fuego verde y Papel; duración de 0.4 a 4 s. Para lograrlo, Nevada guarda en memoria (nunca en disco) una foto reciente de la ventana activa cada 0.3 s.
- Funciona con varios monitores y escalas distintas (DPI por monitor).
- La nieve se esconde en el monitor donde hay algo en pantalla completa (juegos, videos, F11).
- Ícono en la bandeja: **Configuración…** (también con doble clic), pausar, "Hacer un muñeco ahora", "Derretir toda la nieve", "Iniciar con Windows" y Salir.

## Configuración
- **Cantidad de nieve:** de 10 % a 300 %, con atajos (Ligera, Normal, Mucha, Tormenta). Se aplica en vivo mientras mueves el control.
- **Variación natural:** si está activa, la nevada sube y baja sola. Si la apagas, cae siempre la cantidad exacta que elegiste.
- "Guardar" conserva los cambios en `%APPDATA%\Nevada\config.json`; "Cancelar" regresa a como estaba.

## Estilo de los dibujos
Cada personaje se dibuja como **una sola silueta** (el contorno solo va por fuera, así no se notan las uniones entre piezas), con luz desde arriba, sombra abajo y textura de pelo recortadas a la silueta. Las zonas blancas y las rayas del gato naranja se difuminan con el pelaje. La barredora usa degradados de pintura, vidrio y acero, y trae nieve encima. Las herramientas están en `Gfx.cs` (`Silhouette` y `Shade`).

## Requisitos
Windows 10/11 y el **.NET 8 SDK** (`winget install Microsoft.DotNet.SDK.8`).

## Probarlo
```
cd Nevada
dotnet run -c Release
```

## Generar el .exe
Haz doble clic en `compilar.bat` o ejecuta:
```
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publicado
```
Para un .exe que funcione en equipos sin .NET instalado, cambia `--self-contained false` por `true` (queda de ~150 MB).

## Archivos
| Archivo | Qué hace |
|---|---|
| `OverlayWindow.cs` | Capa transparente por monitor, que deja pasar los clics y se pinta con alfa (UpdateLayeredWindow) |
| `WindowTracker.cs` | Enumera las ventanas en orden Z y obtiene sus bordes reales (DWM) y la barra de tareas |
| `Ledge.cs` | Mapa de alturas de la nieve acumulada (ventana o suelo), con deslizamiento y huellas |
| `World.cs` | Simulación: clima, copos, colisiones, la nieve que se cae al mover ventanas y la aparición de muñecos |
| `Plow.cs` | La barredora: raspa la nieve, junta el montón frente a la pala y asusta a los muñecos |
| `WindowSnapshots.cs` | Fotos recientes de las ventanas (PrintWindow, en un hilo aparte) |
| `Burn.cs` | El efecto de quemado: mapa de ruido, orilla encendida, chamuscado y partículas |
| `Cat.cs` | Los gatos (negro y naranja): personalidad, cómo se mueven, te voltean a ver y tiran la nieve, y su dibujo |
| `Monkey.cs` | Los changos: columpio de mano en mano por el borde superior, pausas, y su dibujo (con ropa navideña en temporada) |
| `Ufo.cs` | El ovni de las horas dobles: su vuelo de un extremo de los monitores al otro y su dibujo |
| `Gfx.cs` | Primitivas de dibujo compartidas (elipses, trazos que se adelgazan, curvas) |
| `Snowman.cs` | Muñeco: construcción, gestos (parpadea, voltea), caminata y dibujo |
| `Settings.cs` / `SettingsForm.cs` | Preferencias guardadas y la ventana de configuración |
| `NevadaApp.cs` | Bucle a ~30 fps, menú de la bandeja, pantalla completa e inicio con Windows |

## Valores para ajustar
- `World.FlakesPer1080p`: cantidad base de copos (el 100 % de la configuración).
- `World._nextSnowmanAt` y `40f + Rng.Exp(110f)` en `UpdateSnowmen`: cada cuánto intenta aparecer un muñeco.
- `Snowman._standDur`: cuánto se queda parado antes de irse.
- `Ledge.MaxH`: altura máxima de la nieve.

Si algo falla, los errores se guardan en `%TEMP%\nevada-error.log`.

## Crear el instalador (para compartir)
1. Instala Inno Setup una sola vez: `winget install JRSoftware.InnoSetup`
2. Doble clic en `crear-instalador.bat`.
3. Resultado: `instalador\salida\Nevada-Setup-<versión>.exe`. Ese es el archivo que compartes.

El instalador:
- Incluye .NET, así que la otra persona no necesita instalar nada más.
- Se instala solo para el usuario, sin pedir permisos de administrador.
- Crea acceso en el menú Inicio y, si se elige, en el escritorio y el inicio automático.
- Pide cerrar Nevada si está abierta.
- Agrega desinstalador en "Aplicaciones instaladas".

La versión del instalador se toma sola del `<Version>` de `Nevada.csproj`.

**Aviso de SmartScreen:** como el .exe no está firmado digitalmente, Windows puede mostrar "Windows protegió tu PC". Se continúa con *Más información → Ejecutar de todas formas*. Para quitar el aviso hay que firmar el instalador con un certificado de firma de código.

## Actualizaciones automáticas
Nevada revisa los **Releases** de GitHub del repo indicado en `Updater.cs` (`Repo = "tampiko/nevada"`). Lo hace a los 20 s de arrancar y luego cada 12 h; también puedes usar *Buscar actualizaciones* en el menú. El repo tiene que ser **público**.

Si encuentra una versión más nueva, avisa con una notificación y agrega en el menú la opción *Actualizar a la versión X*. Al aceptar, descarga el instalador, Nevada se cierra, el instalador se ejecuta en silencio y vuelve a abrir Nevada.

**Para publicar una versión nueva:**
```
git tag v0.4.0
git push origin v0.4.0
```
El workflow compila con esa versión, crea el instalador y lo publica como Release. Con eso, todas las copias instaladas se enteran.

La revisión automática se puede apagar en Configuración.

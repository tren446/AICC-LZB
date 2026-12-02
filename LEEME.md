# AICC-LZB para Open Rails

Aplicación externa WPF que muestra únicamente la imagen de AICC proporcionada y dibuja encima las agujas, marcadores de velocidad y barra de distancia con datos de `ServerTCS.cs`.

## Inicio

1. Abre `Server.exe`, que debe escuchar en `127.0.0.1:5090`.
2. Ejecuta el AICC. Se conecta como cliente a `Server.exe` y registra `speed` y las señales LZB; reintenta cada segundo si el servidor aún no está disponible.
3. Open Rails debe tener activa su API local en `127.0.0.1:2150` para leer el amperímetro de cabina.
4. Usa la versión de `Common_TCS_Spain` que incluye `ServerTCS.cs`; `speed` se genera aunque LZB no esté supervisando.

La ventana abre a 1000 × 726 píxeles y se puede redimensionar.

Open Rails y AICC se conectan por separado a `Server.exe`; la aplicación no abre ni ocupa el puerto 5090.

## Datos mostrados

- `speed`: velocidad actual en km/h.
- `lzb::vsoll`: velocidad permitida en km/h.
- `lzb::vziel`: velocidad objetivo en km/h.
- `lzb::zielentfernung`: distancia al objetivo en metros.
- `lzb::supervising`: estado de supervisión; `-1` indica que el control se delega a ASFA.
- `asfa::akt::lzb`: indica si LZB está llevando el control integrado con ASFA.
- `stm::10::isolated`: aislamiento del STM LZB.
- `AMMETER_ABS`: amperímetro de cabina desde `/API/CABCONTROLS`; convierte `RangeFraction` al rango indicado por `MinValue` y `MaxValue` (0–500 A en la cabina consultada).

## Indicadores de la imagen

- Aguja amarilla con contrapeso: velocidad actual, calibrada por las marcas de 10 km/h del velocímetro y limitada entre 0 y 120 km/h.
- Triángulo rojo exterior: VSOLL (velocidad máxima permitida por LZB), móvil sobre el borde del velocímetro; queda en 0 sin supervisión.
- Display rojo inferior: VZIEL (velocidad meta LZB). La velocidad actual permanece en la aguja amarilla.
- Barra vertical: distancia meta de 0 a 2000 m, interpolada según las marcas impresas de 0, 50, 150, 250, 500, 750, 1000, 1500 y 2000 m. Para valores superiores, la barra queda completa y el indicador superior muestra la distancia en km con una cifra decimal.
- Aguja derecha: usa el mismo diseño amarillo con contrapeso y muestra la lectura directa del amperímetro de cabina en escala 0–500 A.

La aguja de intensidad se alimenta directamente de la API local de Open Rails, separada del flujo TCP de `Server.exe`.

El indicador es una simulación visual y no es un equipo de seguridad certificado.

## Compilar

Requiere .NET 10 SDK y Windows Desktop Runtime. Desde esta carpeta:

```powershell
dotnet build .\AICC-LZB.csproj
dotnet run --project .\AICC-LZB.csproj
```

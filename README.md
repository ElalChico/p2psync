<p align="left"><img src="assets/logo.png" width="56" alt="P2PSync"></p>

# P2PSync

Sincroniza carpetas entre PCs por la red local, de forma directa (TCP) y con clave de acceso. Una PC hace de **servidor** (guarda la carpeta maestra) y las demás trabajan con su **copia local**: si el servidor está apagado puedes seguir editando, y al reconectar todo lo pendiente se sube o se baja según corresponda.

[![Descargar](https://img.shields.io/badge/%E2%AC%87%20Descargar-%C3%BAltima%20versi%C3%B3n-2ea44f?style=for-the-badge)](https://github.com/ElalChico/p2psync/releases/latest)

## Descarga directa

| Archivo | Para qué |
|---------|----------|
| [server.exe](https://github.com/ElalChico/p2psync/releases/latest/download/server.exe) | La PC que guarda los archivos (servidor) |
| [cli.exe](https://github.com/ElalChico/p2psync/releases/latest/download/cli.exe) | Las demás PCs (cliente) |

> Los archivos `server.exe` y `cli.exe` necesitan el **.NET 8 Desktop Runtime**. Si no lo tienes, el `INSTALAR-DOTNET.bat` incluido lo instala automáticamente (instalador oficial de Microsoft).

## Uso rápido

1. **Servidor:** abre `server.exe`, elige la **carpeta raíz** a compartir y la **IP del cliente** permitida. Anota la **clave** de 12 dígitos.
2. **Cliente:** abre `cli.exe`, escribe la **IP del servidor**, la **clave** y elige tu **carpeta local**.
3. Usa los botones según lo que necesites:
   - **Publicar → Server** (cliente): sube los cambios de tu carpeta local al servidor.
   - **Sincronizar ← Server** (cliente): trae los cambios del servidor a tu carpeta local.
   - **Publicar → Cliente** (servidor): deja cambios listos para entregar al cliente.
   - **Consultar cambios**: actualiza pendientes y estado en una sola pasada.

## Cómo funciona

- El **servidor** define **qué se comparte** (carpeta raíz y carpetas incluidas) y a qué cliente se le entrega lo publicado.
- El **cliente** define su **carpeta local** de trabajo.
- La comunicación es por **sesión**: el cliente consulta al servidor cada pocos segundos; en cada consulta el servidor puede entregar lo publicado, pedir los cambios del cliente (pull) y recibir el estado de sus pendientes.
- Modo **manual** por defecto: nada se sube ni se baja sin que tú lo pidas. El **modo automático** fusiona los cambios de ambos lados.

## Características

- Conexión directa TCP con **clave de 12 dígitos** (sin compartir unidades de red).
- **Modo manual** por defecto y **modo automático** con fusión de textos.
- Verificación por **hash SHA-256** de cada archivo.
- **Filtro de carpetas**: incluye o excluye carpetas concretas (archivo `.p2psync-filters.txt`).
- **Barra de progreso** real al publicar/sincronizar.
- **Log con colores** (rojo = error, verde = ok, amarillo = pendiente/proceso) y con scroll.
- **Tooltips** en los botones y ajuste a pantalla completa.
- El servidor puede restringir la conexión a una **IP de cliente** concreta y usa **puerto automático**.
- Fusión automática de textos editados en ambas PCs; conserva la versión anterior como `archivo.server-old-<fecha>`.

## Filtro de carpetas

Crea un archivo `.p2psync-filters.txt` en la carpeta que sincronizas (raíz del servidor o carpeta local del cliente) para controlar qué carpetas se sincronizan:

```ini
# Solo estas carpetas:
mode=only
include=ProyectoA
include=ProyectoB

# O excluye carpetas concretas:
exclude=_Backups
exclude=node_modules
```

También puedes pulsar el botón **Carpetas (filtro)** en la ventana para marcarlas sin editar el archivo a mano.

## Compilar desde el código

Requiere Windows con **.NET 8 SDK**:

```cmd
build.cmd
```

Esto genera `build\client\cli.exe` y `build\server\server.exe`.

## Requisitos

- Windows 10 u superior (x64)
- .NET 8 Desktop Runtime (se instala con `INSTALAR-DOTNET.bat` si no está)
- Ambas PCs en la misma red local

## Versión

**v1.5.0** — Ver el [historial de versiones](https://github.com/ElalChico/p2psync/releases) para más detalles.

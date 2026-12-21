<p align="left"><img src="assets/logo.png" width="56" alt="P2PSync"></p>

# P2PSync

Sincroniza carpetas entre PCs por la red local. Una PC hace de **servidor** (guarda la carpeta maestra) y las demás trabajan con su **copia local**: si el servidor está apagado puedes seguir editando, y al reconectar todo lo pendiente se sube solo.

[![Descargar](https://img.shields.io/badge/%E2%AC%87%20Descargar-%C3%BAltima%20versi%C3%B3n-2ea44f?style=for-the-badge)](https://github.com/ElalChico/p2psync/releases/latest)

## Descarga directa

| Archivo | Para qué |
|---------|----------|
| [server.exe](https://github.com/ElalChico/p2psync/releases/latest/download/server.exe) | La PC que guarda los archivos (servidor) |
| [cli.exe](https://github.com/ElalChico/p2psync/releases/latest/download/cli.exe) | Las demás PCs (cliente) |

## Uso rápido

1. **Servidor:** abre `server.exe`, elige la carpeta a compartir y anota la **clave** que muestra.
2. **Cliente:** abre `cli.exe`, escribe la IP del servidor y la clave, y elige tu carpeta local.
3. Pulsa **Sincronizar**: sube lo pendiente y trae los cambios del servidor.

- Varias PCs pueden sincronizar a la vez.
- Si dos personas editan el mismo archivo, las versiones se **fusionan** (o se marcan con `<<<<<<<` si editaron la misma línea).
- El servidor conserva la versión anterior como `archivo.server-old-<fecha>`.

## Características

- Funciona sin conexión: editas en local y se sube al reconectar.
- Fusión automática de textos editados en ambas PCs.
- Verificación por hash SHA-256 de cada archivo.
- Puede montar la carpeta del servidor como unidad de red.
- Ventana con progreso y log.

## Compilar

Requiere Windows con .NET Framework 4 (viene incluido):

```cmd
build.cmd
```

## Requisitos

- Windows 10 o superior
- Ambas PCs en la misma red local

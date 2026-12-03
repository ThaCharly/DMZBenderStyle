# Extraction — instrucciones para agentes de IA

Extraction shooter en primera persona (PvPvE, después modo zombies) hecho en
**Godot 4.7.2 .NET con C#**. Lo trabajan dos personas: una en Windows y otra que
alterna entre Linux y Windows. Este archivo sirve para que cualquier agente
(Claude Code, Codex, Copilot, etc.) prepare la máquina y trabaje igual en
cualquier sistema operativo. `CLAUDE.md` apunta acá.

## 1. Preparar la máquina (una sola vez)

Hace falta, en ambos sistemas:

| Herramienta | Versión | Para qué |
|---|---|---|
| Godot **.NET** (no el común) | 4.7.2 exacto | Editor y motor. El común no corre C#. |
| .NET SDK | 8 o más nuevo | Compilar el C#. El proyecto apunta a `net8.0`. |
| Git | cualquiera reciente | Control de versiones |

Antes de instalar, revisá qué ya existe (`godot --version`, `dotnet --list-sdks`,
`git --version`) y no reinstales lo que ya esté. Pedí permiso antes de usar
`sudo` o instalar algo a nivel sistema, y explicá qué hace cada comando.

### Windows

En PowerShell:

```powershell
winget install --id Git.Git -e
winget install --id Microsoft.DotNet.SDK.8 -e
```

Godot .NET: bajar `Godot_v4.7.2-stable_mono_win64.zip` de
<https://godotengine.org/download/archive/4.7.2-stable/> y descomprimirlo, por
ejemplo en `C:\Godot\`. La carpeta `GodotSharp` tiene que quedar al lado del `.exe`.

Configurar Git para que no cambie los finales de línea (el repo usa LF y
`.gitattributes` ya lo fuerza):

```powershell
git config --global core.autocrlf false
```

### Linux (Ubuntu/Debian)

```bash
sudo apt install git dotnet-sdk-8.0
```

(Si la distro ya trae un SDK más nuevo, por ejemplo 10, sirve igual.)

Godot .NET: bajar `Godot_v4.7.2-stable_mono_linux_x86_64.zip` del mismo link y
descomprimirlo, por ejemplo en `~/Godot4/`.

### Las dos

```bash
git clone https://github.com/ThaCharly/DMZBenderStyle.git
cd DMZBenderStyle
dotnet build             # tiene que dar 0 errores
```

Abrir el proyecto: en Godot, Import → elegir `project.godot`. La primera vez
tarda un poco porque importa todo.

## 2. Correr y probar

Desde el editor: F5. Para probar en red, en el editor ir a
Debug → Customize Run Instances, activar 2 o 3 instancias, F5, y en una ventana
"Crear partida", en las otras "Unirse" (127.0.0.1).

Por línea de comandos (cambiar `godot` por la ruta al ejecutable .NET):

```bash
godot --path . -- --server            # servidor dedicado, sin jugador
godot --path . -- --join=127.0.0.1    # cliente que entra directo
godot --headless --path . -- --server # servidor sin ventana
```

Prueba automática mínima antes de subir cambios de red: un servidor `--headless`
y dos clientes `--headless --join=127.0.0.1` durante unos segundos. En la salida
de cada cliente tienen que aparecer dos líneas `[net] aparece jugador`, una con
`(mío)`, y ninguna línea `ERROR` ni `Exception`.

Prueba de predicción (sección 3): un cliente con `--test-bot` camina solo y,
con `--quit-after N`, al salir imprime cuánto tuvo que corregir:

```bash
godot --headless --path . -- --server &
godot --headless --path . --quit-after 600 -- --join=127.0.0.1 --test-bot --test-lag=100
```

`--test-lag=MS` retrasa los envíos del cliente para simular ping. Resultado
esperado: con 0 ms, 0 correcciones; con 100–200 ms, alguna de 4–6 cm al
aterrizar de un salto y nada más.

Puerto: **7777 UDP**. Para jugar entre casas, el host tiene que abrirlo en el
router o usar una VPN tipo Tailscale/ZeroTier/Radmin.

## 3. Cómo está armado

- `Main.cs` + `main.tscn`: menú, nivel de prueba, red (ENet), aparición de
  jugadores con `MultiplayerSpawner`.
- `Player.cs` + `player.tscn`: jugador en primera persona.
- **El servidor es la autoridad de todo.** Los clientes solo mandan su entrada
  (teclas y mirada) por RPC; el servidor mueve, dispara y calcula daño, y el
  `MultiplayerSynchronizer` lo replica. Cualquier cosa nueva que afecte el juego
  (loot, daño, extracción, bots) se decide en el servidor; el cliente solo pide.
- Todo RPC `AnyPeer` valida quién lo manda (`GetRemoteSenderId()`).
- **Predicción en el cliente** (`Player.cs`): el dueño simula cada entrada numerada
  al instante, la guarda y la manda (con las últimas sin confirmar). El servidor
  simula cada entrada una sola vez y devuelve posición, velocidad, piso y última
  secuencia. El cliente se pone en ese estado y re-simula lo pendiente; la cámara
  absorbe la diferencia de a poco.
  - `Step()` es la única simulación de movimiento y la usan los dos lados. Todo lo
    que cambie el movimiento va ahí y depende solo de la entrada y del estado.
  - Re-simular **solo dentro de `_PhysicsProcess`**: `MoveAndSlide()` fuera del
    tick de física usa el delta del frame de dibujo y la predicción se rompe.
  - El piso se lleva en `_grounded`, no con `IsOnFloor()`, porque este queda viejo
    cuando la reconciliación mueve el cuerpo a mano.
- Los jugadores ajenos se replican con `NetPosition/NetYaw/NetPitch` y se
  interpolan; nunca se replica `position` directo (pisaría la predicción).

## 4. Plan

1. ~~Movimiento y disparo en red~~ (hecho, sin predicción en el cliente)
2. ~~Predicción y reconciliación en el cliente~~ (hecho; falta compensación de lag en disparos)
3. Inventario e items en el mundo
4. Ciclo de partida: entrada, extracción, timer, perder todo al morir
5. Bots PvE
6. Stash persistente entre partidas
7. Modo zombies (hordas; lo pesado en C#/GDExtension si hace falta)

## 5. Reglas de trabajo

- Código, nombres y comentarios: C#, PascalCase en clases y métodos; comentarios
  y textos del juego en español.
- Ramas por tarea (`feature/inventario`, `fix/disparo`), Pull Request a `main`,
  el otro revisa. No hacer push directo a `main` salvo arreglos chicos acordados.
- No subir `.godot/`, `bin/`, `obj/` (ya están en `.gitignore`).
- Escenas `.tscn`: son texto pero los conflictos son feos. Avisar al otro antes
  de tocar una escena que él esté editando.
- Assets pesados (modelos, texturas, audio): cuando empiecen a aparecer, activar
  Git LFS (`git lfs install` y `git lfs track "*.glb" "*.png" "*.wav" "*.ogg"`).
- Antes de subir: `dotnet build` sin errores y la prueba de red de la sección 2.

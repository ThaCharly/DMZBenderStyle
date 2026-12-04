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

### Git LFS (obligatorio)

Texturas, modelos y cielos van por Git LFS. Instalarlo **antes** de clonar o hacer pull:
- Windows: viene con Git para Windows; si no, `winget install GitHub.GitLFS`.
- Linux: `sudo apt install git-lfs` (o el binario de github.com/git-lfs/git-lfs en `~/.local/bin`).
Después, una vez por clon: `git lfs install` y `git lfs pull`. Si en Godot aparecen texturas rosas o
modelos que no cargan, falta este paso (los archivos quedaron como punteros de texto).

## 2. Correr y probar

Desde el editor: F5. Para probar en red, en el editor ir a
Debug → Customize Run Instances, activar 2 o 3 instancias, F5, y en una ventana
"Crear partida", en las otras "Unirse" (127.0.0.1).

Por línea de comandos (cambiar `godot` por la ruta al ejecutable .NET). Los
argumentos del juego van después de `--`:

| Argumento | Qué hace |
|---|---|
| `--server` | servidor dedicado, sin jugador |
| `--host` | crea la partida y juega (sin pasar por el menú) |
| `--join=IP` | se une directo |
| `--name=NOMBRE` | nombre del jugador; es también el nombre de su stash |
| `--test-bot` | el jugador propio entra solo, revisa dos cajas, dispara a los bots que ve y extrae |
| `--test-combat` | (servidor) pone un bot a 12 m de cada jugador que entra |
| `--test-lag=MS` | retrasa los envíos del cliente; con esto el test-bot solo camina en círculo |
| `--quality=bajo\|medio\|alto\|ultra` | fuerza la calidad gráfica (si no, se usa la guardada en `user://graficos.cfg`) |
| `--fps` / `--no-vsync` | muestra el contador de FPS y ms / desactiva vsync para medir |
| `--aa=N` | fuerza el antialiasing: 0 automático, 1 MSAA 4x + SMAA, 2 MSAA 8x + SMAA, 3 SMAA, 4 TAA, 5 FXAA, 6 ninguno |
| `--vista=N` | cámara fija de muestra (0-3), sin partida; 9 = galería de armas. Para comparar con `--screenshot` |
| `--screenshot=RUTA[@S]` | guarda una captura a los S segundos (8 por defecto) y sale |

Prueba automática antes de subir cambios (90 s):

```bash
godot --headless --path . -- --server --test-combat > srv.log &
godot --headless --path . -- --join=127.0.0.1 --test-bot --name=Uno > c1.log &
godot --headless --path . -- --join=127.0.0.1 --test-bot --name=Dos > c2.log &
```

(con `timeout 90` delante en Linux). Tiene que haber líneas `[raid] ... extrajo`
o `murió`, líneas `[combate]`, y **ninguna** `ERROR` ni `Exception` en los tres logs.
Para ver cómo se ve: `godot --path . -- --host --test-bot --screenshot=captura.png@3`.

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

- `Main.cs` + `main.tscn`: menú, mapa (semilla fija, igual en todos), red
  (ENet), navmesh de los bots (lo hornea solo el servidor).
- `Raid.cs`: reglas de la partida, todo del lado del servidor: perfiles y stash
  en disco (`user://stashes/<nombre>.json`), entrar, morir, extraer, reloj,
  cajas que se rellenan, bolsas de caídos, bots que reaparecen, disparos
  (`FireRay`). Las constantes de balance están arriba de todo.
- `Player.cs` + `player.tscn`: jugador en primera persona.
- `Bot.cs` + `bot.tscn`: bot PvE (patrulla, ve/oye, persigue, dispara).
- `LootBox.cs` + `lootbox.tscn`: caja o bolsa; el contenido se replica.
- `Items.cs`: catálogo de objetos (valor, rareza, tipo; la munición viene en cajas).
- `Weapons.cs`: stats de las armas (daño, perdigones, cadencia, cargador,
  recarga, dispersión, retroceso, zoom, alcance). Balance acá.
- `PlayerWeapons.cs`: armas del jugador. El servidor lleva arma en mano,
  cargadores, recarga y valida cada disparo (cadencia, balas, dispersión con
  su propio RNG). El cliente solo pide, aplica retroceso a su mira y muestra.
  Cabeza (último tramo de la cápsula) x2; el daño baja hasta 50 % entre
  `FullRange` y el doble.
- `Hud.cs`: HUD y pantalla de base. Solo muestra.
- `Net.cs`: ayudas para que el host (servidor y jugador a la vez) use los mismos
  RPC que un cliente: `Net.ToServer`, `Net.ToPeer`, `Net.Sender`.
- El mundo es continuo: cada jugador tiene su propio reloj (15 min) desde que
  entra; las cajas vacías se rellenan a los 4 min; los bots vuelven a los 45 s.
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
3. ~~Inventario e items en el mundo~~ (cajas, bolsas, mochila de 12)
4. ~~Ciclo de partida~~ (entrada, 4 extracciones, reloj de 15 min, perder todo al morir)
5. ~~Bots PvE~~ (navmesh, vista/oído, persecución, disparo con dispersión)
6. ~~Stash persistente~~ (JSON por nombre en el servidor; entrás con hasta 2 botiquines)
7. ~~Armas y munición~~ (5 armas, 4 municiones, recarga, apuntar, cabeza x2)
8. Arte y sonido. Hecho: dirección visual (atardecer sucio estilo Hunt, niebla volumétrica, AgX,
   materiales triplanares con ruido en `Graphics.cs`), presets Bajo/Medio/Alto/Ultra (F2) y contador
   de FPS (F3). Antialiasing elegible; por defecto sin TAA (Bajo FXAA, Medio SMAA, Alto/Ultra
   MSAA 4x + SMAA); con TAA, Bajo/Medio reescalan con FSR 2.2, si no con FSR 1.
   Mapa: ciudad holandesa estilo Vondel/Ámsterdam (`City.cs`, 140 × 140 m): canal con agua, muelles
   empedrados, escaleras y 3 puentes; calles de asfalto con veredas; manzanas de casas angostas de
   ladrillo de 3 a 5 pisos con frontones (cada casa en pocas mallas combinadas); locales con interior y
   callejones a los patios; una plaza. Texturas PBR de ambientCG (`texturas/`), objetos de Poly Haven
   (`modelos/polyhaven/`), árboles propios, cielo HDRI (`cielo/`). Armas: pistola y tirador de
   Poly Haven, el resto de Quaternius. Todo CC0, detalle en `modelos/LICENCIA.txt`. Falta: personajes,
   sonido, animaciones de armas.
   Objetivos: RTX 5050 laptop en Alto/Ultra a 1080p 60-72 FPS; GTX 1650 laptop en Medio a 1080p 60.
   Pendiente DLSS: Godot no lo trae; solo existe en forks del motor (rama RTX de NVIDIA, Diginaat/godot)
   vía Streamline. Decidir más adelante si se usa un fork compilado con .NET. FSR 3.1 (reescalado) está
   en un PR de Godot (#111631); cambiarlo cuando entre estable.
9. Modo zombies (hordas; lo pesado en C#/GDExtension si hace falta)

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

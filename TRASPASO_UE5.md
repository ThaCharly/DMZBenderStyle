# Traspaso a Unreal Engine 5.8

Este documento es para el agente (Claude Code) que siga el proyecto en Windows,
en Unreal. Resume lo que se hizo en Godot, por qué se cambia de motor, el diseño
del juego y cómo trabajar con el dueño del proyecto. Leelo entero antes de empezar.

El código en Godot (C#) queda en este repo como referencia: los archivos `.cs`
son la fuente de verdad para reglas y números. Portar el **diseño**, no la
estructura: en Unreal hay que usar lo que el motor ya trae.

## Por qué se deja Godot

El dueño probó el juego jugable (ciudad, bots, armas, extracción) y no le
convenció la imagen:

- **Ghosting** aun sin TAA. En Godot, SSAO, SSIL, SSR, SDFGI y la niebla
  volumétrica se calculan a media resolución y se acumulan entre cuadros:
  al moverse dejan estelas. Apagarlos deja una imagen plana.
- **Aliasing**: MSAA solo suaviza bordes de geometría; el brillo de ladrillos
  y adoquines titila. FXAA/SMAA no alcanzan. Ladrillos "pixelados".
- Godot no tiene DLSS oficial (solo forks).

**Odia el TAA** (y el borroneo/ghosting tipo RDR2). Cualquier decisión de
render tiene que priorizar una imagen limpia en movimiento.

## Dirección de arte y técnica

- Referencia nueva: **Ready or Not** (UE4). Antes: Hunt: Showdown / Arc Raiders,
  con la suciedad de Hunt pero sin que todo esté destruido. Realista pero no
  hiperrealismo de demo de UE5.
- Plan de render propuesto (validar con el dueño en la prueba):
  - **Iluminación horneada** (GPU Lightmass), sin Lumen ni Nanite por defecto.
    Menos efectos temporales → menos ghosting, y rinde en hardware modesto.
  - Antialiasing a comparar en la prueba: **DLAA / DLSS 4** (plugin oficial de
    NVIDIA), **MSAA 4x con el Forward Renderer**, y TSR como referencia.
    TAA/TSR solo como opción, nunca por defecto si hay alternativa.
  - Texturas en resolución suficiente para fachadas (2K/4K), anisotrópico alto.
- Hardware objetivo:
  - Dueño: laptop RTX 5050 → Alto/Ultra a 1080p, 60–72 FPS.
  - Amigo: laptop GTX 1650 (4 GB) → Medio.
  - Bajo: algo como Ryzen 5 5500U con Vega 7.
- Assets: **solo gratis por ahora**. Fuentes usadas: ambientCG (texturas PBR,
  CC0), Poly Haven (modelos y HDRI, CC0), Quaternius (CC0). Revisar qué hay
  gratis en Fab hoy. Créditos en `modelos/LICENCIA.txt`.

## Primer paso: prueba, no portar todavía

Antes de portar sistemas, una prueba visual para que el dueño decida con sus ojos:

1. Proyecto C++ nuevo en UE 5.8 (en un repo o carpeta aparte, a definir con él).
2. Una calle de la ciudad holandesa: fachadas de ladrillo, adoquín, asfalto,
   un tramo de canal. Texturas de ambientCG (Bricks*, PavingStones*, Asphalt*).
3. Personaje en primera persona en C++ con un arma en mano.
4. Luz horneada + cielo de tarde (HDRI `qwantani_sunset_puresky` de Poly Haven,
   sol bajo).
5. Un selector en juego para alternar DLAA / DLSS / MSAA forward / TSR y ver
   los FPS (en el Godot eran F2 calidad, F3 FPS).

Si le convence, recién ahí portar.

## Reglas para el código

- **Todo en C++.** Al dueño le encanta C++. **No quiere Blueprints**: usarlos
  solo como capa de datos (subclase vacía de una clase C++ que asigna malla,
  sonido, material), el Animation Blueprint mínimo indispensable y nada de
  lógica en nodos. HUD en Slate o UMG con lógica en C++.
- Multijugador servidor-autoritativo. Usar la replicación de Unreal y
  `CharacterMovementComponent` (predicción y reconciliación ya resueltas): en
  Godot eso se hizo a mano, no copiarlo.
- Comentarios y textos del juego en **español rioplatense**, como el resto.

## El juego

Extraction shooter en primera persona. Modo PvPvE ahora, **modo zombies** después.
Repo: `ThaCharly/DMZBenderStyle` (privado).

### Ciclo de partida (ver `Raid.cs`)

- Base/stash → entrás a la incursión con hasta 2 botiquines, tu arma y 3 cajas
  de munición por arma.
- Reloj de **15 min** por jugador desde que entra. Mundo continuo: los
  jugadores entran en distintos momentos.
- **4 extracciones**; quedarse **6 s** dentro de un radio de 4 m. Lo que sacás va
  al stash (JSON por nombre de jugador, guardado en el servidor).
- Morir: todo lo que llevabas queda en una **bolsa** en el piso (dura 10 min),
  cualquiera la puede saquear.
- 28 cajas de loot que se rellenan a los 4 min; 7 bots que reaparecen a los 45 s.
  Los jugadores no aparecen a menos de 25 m de una extracción.
- Mochila de 16 lugares. E revisa (agarra lo más valioso primero), H botiquín
  (+40), Tab mochila.

### Jugador (`Player.cs`)

Caminar 5 m/s, correr 8, salto 4.8, vida 100, interacción a 3 m.

### Armas (`Weapons.cs`)

| Arma | Munición | Daño | Perdigones | Intervalo (s) | Auto | Cargador | Recarga (s) | Alcance pleno (m) |
|---|---|---|---|---|---|---|---|---|
| Pistola (inicial) | 9 mm | 28 | 1 | 0.16 | no | 12 | 1.4 | 20 |
| Subfusil | 9 mm | 20 | 1 | 0.075 | sí | 30 | 2.0 | 22 |
| Escopeta | cal. 12 | 12 | 9 | 0.85 | no | 6 | 2.6 | 12 |
| Rifle de asalto | 5.56 | 26 | 1 | 0.10 | sí | 30 | 2.3 | 45 |
| Rifle de tirador | 7.62 | 75 | 1 | 0.55 | no | 10 | 2.8 | 100 |

- Daño completo hasta el alcance pleno; baja linealmente hasta 50 % al doble.
- Cabeza ×2. Hitscan.
- Dispersión distinta desde la cadera, apuntando y moviéndose; retroceso
  vertical. Valores exactos en `Weapons.cs`.
- El tirador muestra una mira telescópica al apuntar.

### Objetos (`Items.cs`)

Chatarra 50, cables 120, botiquín 250, batería 300, placa 800, disco duro 1500,
lingote de oro 5000, más munición y armas como objetos con valor. Cada uno tiene
un peso de rareza para el loot (tabla en `Items.cs`).

### Bots (`Bot.cs`)

- Patrulla por navmesh a 3 m/s y persigue a 4.5 m/s. Prefiere pelear a 12 m,
  moviéndose de costado.
- Vista: 40 m en un cono (dot 0.55, unos 113°) con línea de vista real. A menos
  de 3 m te detecta igual.
- **Tiempo de reacción** de 0.45–0.9 s al verte, y más dispersión durante el
  primer 1.5 s.
- Oye los disparos de jugadores a 55 m y va a investigar. Si le pegan, se da
  vuelta hacia el que tiró.
- 12 de daño por tiro; dispersión que crece con la distancia y si corrés.
  Olvida a los 8 s.

### Feedback de combate (lo pidió el dueño tras jugar)

Sin esto el juego le resultaba injusto:

- **Flecha de dirección de daño** alrededor de la mira.
- **Sonido 3D** de disparos.
- **Barra de vida** y viñeta roja con vida baja.
- Marcador de impacto (distinto para la cabeza).
- Fogonazo.

Al apuntar, las miras tienen que quedar en el centro de la pantalla.

### Mapa (`City.cs`)

Ciudad holandesa inspirada en **Vondel (DMZ)**, de 140×140 m:

- Un **canal** que la cruza de este a oeste, con muelles de adoquín, escaleras
  al agua y 3 puentes.
- Calles de asfalto con veredas.
- Manzanas de casas de canal angostas, de ladrillo, de 3 a 5 pisos, con techos
  a dos aguas o planos.
- Muchos locales en planta baja; algunos se pueden recorrer por dentro y otros
  tienen la persiana cerrada.
- Callejones a patios interiores, una plaza con monumento, faroles, autos
  tapados, contenedores.
- Muro perimetral de ladrillo.

Para la prueba de UE5 alcanza con una calle y un tramo de canal.

## Cómo trabajar con el dueño

- Habla español rioplatense; responder igual, directo, sin vueltas.
- Quiere **autonomía**: trabajar solo hasta que haya algo jugable, dejar las
  decisiones abiertas de lado y listarlas al final.
- Mandarle **capturas** de lo que se hace.
- No pagar nada por ahora (assets, servicios).
- Miles con espacio: 1 000.
- Explicar cualquier cambio al sistema. Los comandos con privilegios de
  administrador los corre él.
- Descargas: avisar qué se baja y cómo se desinstala.
- Trabaja con un amigo en Windows y él alterna Linux/Windows: dejar
  instrucciones de instalación en un `AGENTS.md` para ambos.
- Git LFS para binarios (jpg, png, hdr, exr, fbx, glb, uasset/umap en Unreal).

## Pendiente que quedó de Godot

- DLSS se investigó: en Godot solo en forks. En Unreal es el plugin oficial.
- No hubo modo zombies todavía.
- Rama `feature/feedback`: feedback de combate (sonidos, flechas de daño, barra
  de vida, bots con reacción y oído, apuntado corregido, niebla sin reproyección).

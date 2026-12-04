# Traspaso a Unreal Engine 5.8

Este documento es para el agente (Claude Code) que arranque el proyecto en
Windows, en Unreal Engine 5.8 (ya instalado, con Visual Studio). Tiene el diseño
del juego, la dirección visual y cómo trabajar con el dueño. Leelo entero antes
de empezar. Se arranca de cero: no hay código previo que portar.

## Lo más importante sobre la imagen

El dueño **odia el TAA** y cualquier ghosting o borroneo al moverse (el tipo de
RDR2), y también el aliasing que hace titilar ladrillos y adoquines. Ya descartó
un prototipo justamente por eso. Toda decisión de render tiene que priorizar una
**imagen nítida y limpia en movimiento**.

## Dirección de arte y técnica

- Referencias: **Ready or Not** (UE4) en lo técnico y visual, y **DMZ** (el modo
  de Call of Duty: Modern Warfare II, 2022) en el tono y el tipo de mapa.
  Son referencias, **no una copia**: el juego tiene que tener estética propia.
- Realista y equilibrado, no hiperrealismo de demo de UE5. Nada de mugre o
  destrucción exagerada por ahora (el desgaste se verá más adelante).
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
- Assets: **solo gratis por ahora**. En este repo quedan assets CC0 ya bajados:
  `texturas/` (ambientCG, PBR), `modelos/polyhaven/` (Poly Haven, glTF 1K),
  `modelos/` resto (Quaternius, FBX: al dueño le parecieron demasiado low-poly)
  y `cielo/` (HDRI de Poly Haven). Créditos en `modelos/LICENCIA.txt`.
  Revisar también qué hay gratis en Fab hoy.

## Primer paso: prueba, no portar todavía

Antes de portar sistemas, una prueba visual para que el dueño decida con sus ojos:

1. Proyecto C++ nuevo en UE 5.8 (en un repo o carpeta aparte, a definir con él).
2. Una calle de la ciudad holandesa: fachadas de ladrillo, adoquín, asfalto,
   un tramo de canal. Texturas de ambientCG (Bricks*, PavingStones*, Asphalt*).
3. Personaje en primera persona en C++ con un arma en mano.
4. Luz horneada + cielo de tarde (HDRI `qwantani_sunset_puresky` de Poly Haven,
   sol bajo).
5. Un selector en juego para alternar DLAA / DLSS / MSAA forward / TSR y ver
   los FPS (F2 cambia calidad, F3 muestra FPS).

Si le convence, recién ahí portar.

## Reglas para el código

- **Todo en C++.** Al dueño le encanta C++. **No quiere Blueprints**: usarlos
  solo como capa de datos (subclase vacía de una clase C++ que asigna malla,
  sonido, material), el Animation Blueprint mínimo indispensable y nada de
  lógica en nodos. HUD en Slate o UMG con lógica en C++.
- Multijugador servidor-autoritativo. Usar la replicación de Unreal y
  `CharacterMovementComponent` (predicción y reconciliación ya resueltas).
- Comentarios y textos del juego en **español rioplatense**, como el resto.

## El juego

Extraction shooter en primera persona. Modo PvPvE ahora, **modo zombies** después.
Repo: `ThaCharly/DMZBenderStyle` (privado).

### Ciclo de partida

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

### Jugador

Caminar 5 m/s, correr 8, salto 4.8, vida 100, interacción a 3 m.

### Armas

| Arma | Munición | Daño | Perdigones | Intervalo (s) | Auto | Cargador | Recarga (s) | Alcance pleno (m) |
|---|---|---|---|---|---|---|---|---|
| Pistola (inicial) | 9 mm | 28 | 1 | 0.16 | no | 12 | 1.4 | 20 |
| Subfusil | 9 mm | 20 | 1 | 0.075 | sí | 30 | 2.0 | 22 |
| Escopeta | cal. 12 | 12 | 9 | 0.85 | no | 6 | 2.6 | 12 |
| Rifle de asalto | 5.56 | 26 | 1 | 0.10 | sí | 30 | 2.3 | 45 |
| Rifle de tirador | 7.62 | 75 | 1 | 0.55 | no | 10 | 2.8 | 100 |

- Daño completo hasta el alcance pleno; baja linealmente hasta 50 % al doble.
- Cabeza ×2. Hitscan.
- Dispersión (desvío típico en radianes) desde la cadera / apuntando / extra
  al moverse, retroceso vertical por tiro (rad) y FOV al apuntar:

| Arma | Cadera | Apuntando | Moviéndose | Retroceso | FOV apuntando |
|---|---|---|---|---|---|
| Pistola | 0.020 | 0.006 | 0.02 | 0.020 | 65 |
| Subfusil | 0.030 | 0.012 | 0.02 | 0.012 | 62 |
| Escopeta | 0.065 | 0.050 | 0.01 | 0.060 | 65 |
| Rifle de asalto | 0.028 | 0.004 | 0.03 | 0.014 | 55 |
| Rifle de tirador | 0.050 | 0.001 | 0.05 | 0.045 | 28 |

  FOV normal: 80.
- El tirador muestra una mira telescópica al apuntar.

### Objetos

Valor y peso de rareza en el loot (más peso = más común):

| Objeto | Valor | Peso | | Objeto | Valor | Peso |
|---|---|---|---|---|---|---|
| Chatarra | 50 | 34 | | Munición 9 mm (×30) | 60 | 14 |
| Cables | 120 | 22 | | Munición 5.56 (×30) | 120 | 8 |
| Botiquín (+40) | 250 | 10 | | Cartuchos cal. 12 (×12) | 90 | 7 |
| Batería | 300 | 10 | | Munición 7.62 (×20) | 200 | 4 |
| Placa de circuito | 800 | 5 | | Pistola | 200 | 5 |
| Disco duro | 1 500 | 3 | | Subfusil | 700 | 3 |
| Lingote de oro | 5 000 | 1 | | Escopeta | 650 | 3 |
| | | | | Rifle de asalto | 1 400 | 2 |
| | | | | Rifle de tirador | 2 200 | 1 |

### Bots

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

### Feedback de combate

Imprescindible: sin esto el combate se siente injusto.

- **Flecha de dirección de daño** alrededor de la mira.
- **Sonido 3D** de disparos.
- **Barra de vida** y viñeta roja con vida baja.
- Marcador de impacto (distinto para la cabeza).
- Fogonazo.

Al apuntar, las miras tienen que quedar en el centro de la pantalla.

### Mapa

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
- Git LFS para binarios (jpg, png, hdr, exr, fbx, glb, gltf, bin, uasset, umap).
- Ramas por tarea (`feature/...`), merge a `main` y push cuando funciona.

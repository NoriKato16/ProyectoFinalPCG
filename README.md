# ProyectoFinalPCG

Herramienta de iniciativa mixta para diseñar mapas de exploración y plataformas 2D en Unity. El diseñador dibuja salas, retoca tiles y protege zonas del mapa. El asistente propone variaciones con Wave Function Collapse (WFC) o cadenas de Markov, las evalúa y recomienda una. El diseñador decide cuál aplicar y puede seguir editando el resultado.

[Página del proyecto en itch.io](https://themob-00.itch.io/2d-level-assistant)

## Integrantes

Noriyuki Kato, Matías Ortega
## Instalación

1. Instala **Unity 6000.4.1f1** desde Unity Hub. [Versión del proyecto](ProjectSettings/ProjectVersion.txt)
2. Clona el repositorio.

   ```sh
   git clone https://github.com/NoriKato16/ProyectoFinalPCG.git
   ```

3. En Unity Hub, añade la carpeta `ProyectoFinalPCG` como proyecto local y ábrela. Unity Package Manager resuelve las dependencias del proyecto, entre ellas **Universal Render Pipeline 17.4.0**, **Input System 1.19.0**, **2D Sprite 1.0.0** y el módulo **Tilemap**. [Manifiesto de paquetes](Packages/manifest.json)
4. Abre [SampleScene](Assets/Scenes/SampleScene.unity) y selecciona **PCG → Herramienta de mapas** en el menú de Unity.

## Uso en Unity

1. **Genera un mapa.** Puedes usar el de `SampleScene` o pulsar **Nuevo mapa** para empezar con una grilla vacía. El tamaño admite de 1 a 12 salas de ancho y de 1 a 10 de alto. En **Asistido**, elige **WFC** o **Markov** y pulsa **Generar**. Si no hay una región activa, el asistente rellena las salas vacías.
2. **Revisa las alternativas.** Solicita entre 1 y 8 propuestas. Selecciona una para previsualizarla y ver sus métricas y semilla. La estrella marca la recomendación. Pulsa **Aceptar** para incorporarla al mapa o **Rechazar** para descartarla. En **Opciones avanzadas** puedes fijar la semilla y ajustar los pesos de los criterios. WFC también permite elegir el vecindario y el máximo de retrocesos.
3. **Edita el mapa.** En **Normal**, pinta o borra tiles. En **Asistido → Dibujar salas**, cambia el tipo de sala para modificar la estructura del mapa.
4. **Refina una zona.** Usa **Elegir salas**, arrastra sobre el mapa y pulsa **Nueva región con la selección**. En **Opciones avanzadas** puedes asignar o quitar salas de una región y proteger o desproteger las que selecciones. Genera de nuevo con la región activa y decide si aplicas alguna propuesta.
5. **Guarda y prueba.** **Guardar** persiste el mapa en la escena. **Construir** crea los Tilemaps con sus colisiones y busca una posición válida para el jugador. **Ver en escena** enfoca el mapa construido. Si el jugador quedó ubicado, pulsa **Play** para probarlo. En teclado, usa **A/D** o **←/→** para moverte, **Espacio** para saltar y **Shift izquierdo** para el dash. [Controles del jugador](Assets/InputSystem_Actions.inputactions)

## Representación del mapa

WFC y Markov utilizan la misma grilla de salas. Cada celda indica el tipo de sala, la región a la que pertenece y si está protegida. Cada sala se expande a un bloque de **9 × 7 tiles**. Las dos salas deben tener salida hacia el borde que comparten para que la plantilla abra un paso. Hacia una sala todavía sin generar la salida queda abierta, para poder unirse después. Al regenerar una región solo se reescriben sus salas no protegidas: el resto del mapa, incluidos los retoques manuales, no cambia, y las salas nuevas se adaptan a las salidas que ya tienen sus vecinas. Esta estructura permite cambiar la distribución de salas y retocar su detalle por separado. [Expansión de salas](Assets/Scripts/Generation/RoomExpander.cs)

| ID de sala | Tipo | Salidas |
| --- | --- | --- |
| `M` | Macizo | Cerrado |
| `S` | Sala | Norte, este, sur y oeste |
| `H` | Pasillo horizontal | Este y oeste |
| `V` | Pasillo vertical | Norte y sur |
| `X` | Cruce | Norte, este, sur y oeste |

El catálogo de detalle contiene **Roca** (`R`), **Caverna** (`V`), **Agua** (`A`), **Plataforma** (`P`) y **Puerta** (`D`). Los símbolos de salas y tiles se interpretan según el catálogo correspondiente. Una representación alternativa sería una única grilla de tiles con la que los algoritmos generaran directamente cada pared, plataforma y abertura. [Catálogo de salas](Assets/SalasTileSet.asset) · [Catálogo de tiles](Assets/TerrenoTileSet.asset)

## Entrenamiento y recursos visuales

- La matriz de generación predeterminada es [salas_ampliadas.txt](Assets/TrainingData/salas_ampliadas.txt), con **15 mapas de ejemplo en 27 × 135 celdas**. Incluye los seis mapas de la matriz original de salas. El asistente aprende de la matriz asignada al catálogo de salas. El catálogo de detalle tiene asignada [terreno_ejemplo.txt](Assets/TrainingData/terreno_ejemplo.txt).
- En **Tiles y salas → Cargar matriz de salas…**, selecciona un `.txt` o `.csv`. Usa una matriz rectangular de hasta 4.096 celdas, con la fila superior primero y símbolos de un carácter definidos en el catálogo de salas. Los símbolos se pueden separar por comas. **Exportar salas como matriz…** permite reutilizar un mapa editado como ejemplo y escribe las salas vacías como macizo (`M`). [Lectura de matrices](Assets/Scripts/Core/TileSet.cs) · [Exportación](Assets/Scripts/Core/TrainingMatrix.cs)
- En **Tiles y salas → Editar → Tiles**, puedes cambiar el color o asignar sprites y prefabs al catálogo de detalle desde el editor. **Construir** utiliza esos recursos para materializar el mapa en la escena. [Construcción de la escena](Assets/Editor/MapBuilder.cs)

## Algoritmos

**Wave Function Collapse.** Aprende qué pares de salas aparecen en cada dirección y sus frecuencias. Cada celda editable parte con un conjunto de candidatos y las salas fijas aportan restricciones. El algoritmo elige la celda de menor entropía, selecciona un tipo según sus pesos y propaga las restricciones a sus vecinos. Si un conjunto queda vacío, retrocede y prueba otra alternativa. Admite 4 vecinos cardinales u 8 con diagonales. Si agota las alternativas o el límite de retrocesos, informa el fallo. [WFCRegionGenerator.cs](Assets/Scripts/Generation/WFCRegionGenerator.cs)

**Cadenas de Markov.** Aprende cuántas veces aparece un tipo de sala dado el par de vecinos izquierdo e inferior. Recorre el mapa de abajo hacia arriba y cada fila de izquierda a derecha. Antes de muestrear un tramo, comprueba si puede completarlo con transiciones horizontales y respetar los vecinos fijos. En la fila inferior inicial usa las frecuencias del borde inferior de la muestra. Si falta evidencia para el par de vecinos, combina las transiciones disponibles por separado. Si tampoco hay candidatos con ese criterio, conserva la continuidad horizontal y puede relajar la transición vertical entre salas generadas. [MarkovRegionGenerator.cs](Assets/Scripts/Generation/MarkovRegionGenerator.cs)

### Comparación técnica

Se generó un mapa por semilla, de la **1 a la 100**, para cada algoritmo y escenario con [salas_ampliadas.txt](Assets/TrainingData/salas_ampliadas.txt). La grilla fue de **8 × 6** salas y WFC tuvo un límite de **10.000 retrocesos**. Las pruebas ejecutaron el código C# de los generadores fuera del editor de Unity.

En el escenario con protección se fijaron `M (0, 0)`, `H (2, 1)`, `V (5, 2)`, `X (4, 3)` y `S (7, 3)`, con el origen en la esquina inferior izquierda. El resto de la grilla empezó vacío. Cada cifra cuenta los mapas con al menos un par de salas vecinas en vertical que no aparece, en ese mismo orden de abajo hacia arriba, en la matriz de entrenamiento.

| Algoritmo | Mapa inicial vacío | Mapa con cinco salas protegidas |
| --- | ---: | ---: |
| WFC con 4 vecinos | 0 de 100 | 0 de 100 |
| WFC con 8 vecinos | 0 de 100 | 0 de 100 |
| Markov | 0 de 100 | 0 de 100 |

Los **600 intentos** se completaron. Las cinco salas protegidas conservaron su tipo en todas las ejecuciones de ese escenario. La matriz contiene 19 de las 25 parejas verticales posibles entre los cinco tipos de sala.

## Heurísticas y recomendación

Las propuestas se evalúan sobre el mapa expandido a tiles. La conectividad y la cobertura usan el mayor componente de tiles marcados como transitables, con un vecindario de cuatro direcciones. [Heuristics.cs](Assets/Scripts/Evaluation/Heuristics.cs)

| Criterio | Medición | Utilidad para el diseño |
| --- | --- | --- |
| Conectividad | Tiles del mayor componente divididos por el total de tiles transitables. | Favorece que una mayor parte del espacio transitable pertenezca a una sola zona. |
| Cobertura | Media geométrica de las fracciones de filas y columnas que ocupa ese componente. | Favorece que la zona principal se extienda en ambos ejes del mapa. |
| Limpieza | Uno menos la proporción de tiles pintados que carecen de un vecino del mismo tipo. | Reduce los tiles aislados y favorece formas continuas. |

Antes de decidir, el panel muestra las tres métricas del mapa actual (**Antes**) junto a las de la propuesta elegida (**Después**) y su diferencia. El asistente normaliza cada criterio entre las alternativas de la misma solicitud y calcula un promedio ponderado de 0 a 100. Los pesos iniciales son **0,4** en conectividad, **0,4** en cobertura y **0,2** en limpieza. La propuesta con mayor puntaje queda recomendada. Cambiar los pesos reordena las propuestas existentes. Para comparar mapas de solicitudes distintas, usa los valores de cada criterio. [MapEvaluator.cs](Assets/Scripts/Evaluation/MapEvaluator.cs) · [ProposalService.cs](Assets/Scripts/Generation/ProposalService.cs)



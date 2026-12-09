using System.Collections.Generic;
using System.IO;
using Laboratorios.Lab10.WaveFunctionCollapse;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

/*
 * ========================================================
 * CONSTRUIR EL MAPA 2D EN LA ESCENA
 * ========================================================
 *
 * Convierte el MapGrid (datos) en un mapa 2D de verdad, con Tilemaps de Unity. Un Tilemap por tipo de fisica
 * (el campo "colision" de cada tile en el TileSet):
 *
 *   Fondo        tiles sin colision, incluida la caverna detrás de las plataformas
 *   Suelo        tiles solidos (roca)                             colision 2D fusionada en una sola forma
 *   Plataformas  tiles de un solo sentido                          se pueden subir desde abajo y pisar desde arriba
 *   Puertas      tiles de puerta                                   zona disparadora (trigger): no bloquea
 *
 * Un Tilemap con CompositeCollider2D fusiona las celdas vecinas en una sola forma: el personaje no se
 * "engancha" en las uniones entre cuadros, como pasaria con un collider por celda.
 *
 * Si un tile tiene PREFAB asignado en el TileSet, en su lugar se instancia el prefab (con su propia fisica).
 * Si tiene SPRITE, se usa; si no, un cuadrado del color del tile (prototipado rapido).
 *
 * Los Tilemaps cuelgan de un objeto "Mapa", hijo del objeto con los datos de edición. Al construir de nuevo
 * se reemplaza ese hijo. Las regiones de la herramienta solo existen en los datos de edición.
 */
public static class MapBuilder
{
    public const string RootName = "Mapa";

    private const string TileFolder = "Assets/Generated/Tiles";
    private const string SpriteFolder = "Assets/Generated/Sprites";
    private const string SpritePath = SpriteFolder + "/Cuadrado.png";
    private const string PlayerPath = "Assets/Player/Jugador.prefab";
    private const int CardinalSides = 4;
    private const int AllSides = (1 << CardinalSides) - 1;
    // Un giro exacto evita desplazar los vértices del collider de cuadrícula.
    private static readonly Matrix4x4 ClockwiseQuarterTurn = new(
        new Vector4(0f, -1f, 0f, 0f), new Vector4(1f, 0f, 0f, 0f),
        new Vector4(0f, 0f, 1f, 0f), new Vector4(0f, 0f, 0f, 1f));

    private sealed class RockCaveBorders
    {
        public readonly RoomExpander.FineTiles Terrain;
        public readonly (Tile tile, Matrix4x4 rotation)[] Variants = new (Tile, Matrix4x4)[AllSides + 1];

        public RockCaveBorders(RoomExpander.FineTiles terrain) => Terrain = terrain;

        public int CaveMask(MapGrid grid, int x, int y)
        {
            int mask = 0;
            for (int side = 0; side < CardinalSides; side++)
            {
                Vector2Int offset = TileSet.Offsets[side];
                int neighborX = x + offset.x;
                int neighborY = y + offset.y;
                if (neighborX >= 0 && neighborX < grid.Width && neighborY >= 0 && neighborY < grid.Height
                    && grid.GetTiles(neighborX, neighborY) == Terrain.open)
                {
                    mask |= 1 << side;
                }
            }

            return mask;
        }
    }

    public class BuildReport
    {
        public int solid;
        public int platforms;
        public int doors;
        public int background;
        public int prefabs;
        public int skipped;
        public bool playerPlaced;
        public string error;
        public int Total => solid + platforms + doors + background + prefabs;
    }

    public static Transform FindBuilt(MapGridComponent target)
    {
        if (target == null)
        {
            return null;
        }

        foreach (Transform child in target.transform)
        {
            if (child.name == RootName && child.GetComponent<Grid>() != null
                && child.Find("Fondo") != null && child.Find("Suelo") != null
                && child.Find("Plataformas") != null && child.Find("Puertas") != null)
            {
                return child;
            }
        }

        return target.transform.Find("Mapa construido");
    }

    public static BuildReport Build(MapGridComponent target, TileSet tileSet)
    {
        var informe = new BuildReport();
        var grid = target.Grid;

        if (!HasBuildableTile(grid, tileSet))
        {
            informe.error = "El mapa está vacío. Genera y acepta una propuesta o pinta tiles antes de construir.";
            return informe;
        }

        var playerAsset = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
        var playerPrefab = playerAsset != null ? playerAsset.GetComponent<PlayerController2D>() : null;
        if (playerPrefab == null)
        {
            informe.error = "Falta el prefab del jugador en " + PlayerPath;
            return informe;
        }

        var cuadrado = EnsureSquareSprite();
        var tiles = BuildTileAssets(tileSet, cuadrado);
        var rockBorders = BuildRockBorders(tileSet);
        AssetDatabase.SaveAssets();

        var anterior = FindBuilt(target);
        var raiz = new GameObject(RootName);
        raiz.transform.SetParent(target.transform, false);
        try
        {
            PopulateRoom(raiz.AddComponent<Grid>(), grid, tileSet, tiles, rockBorders, playerPrefab, anterior, informe);
        }
        catch
        {
            Object.DestroyImmediate(raiz);
            throw;
        }

        if (anterior != null)
        {
            Undo.DestroyObjectImmediate(anterior.gameObject);
        }

        Undo.RegisterCreatedObjectUndo(raiz, "Construir mapa");
        return informe;
    }

    private static void PopulateRoom(Grid layout, MapGrid grid, TileSet tileSet, TileBase[] tiles,
        RockCaveBorders rockBorders, PlayerController2D playerPrefab, Transform anterior, BuildReport informe)
    {
        var root = layout.transform;
        var fondo = CreateTilemap(root, "Fondo", -1);
        var suelo = CreateTilemap(root, "Suelo", 1);
        var plataformas = CreateTilemap(root, "Plataformas", 2);
        var puertas = CreateTilemap(root, "Puertas", 3);

        TileBase fondoCaverna = null;
        for (int i = 0; i < tileSet.Tiles.Count; i++)
        {
            if (tileSet.Tiles[i].id == "V")
            {
                fondoCaverna = tiles[i];
                break;
            }
        }

        var posiciones = new Dictionary<Tilemap, List<Vector3Int>>
        {
            { fondo, new List<Vector3Int>() }, { suelo, new List<Vector3Int>() },
            { plataformas, new List<Vector3Int>() }, { puertas, new List<Vector3Int>() }
        };
        var piezas = new Dictionary<Tilemap, List<TileBase>>
        {
            { fondo, new List<TileBase>() }, { suelo, new List<TileBase>() },
            { plataformas, new List<TileBase>() }, { puertas, new List<TileBase>() }
        };
        var rockChanges = new List<TileChangeData>();
        var fondosDePlataforma = new List<Vector3Int>();

        Transform contenedorPrefabs = null;

        for (int x = 0; x < grid.Width; x++)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                int tile = grid.GetTiles(x, y);

                // Celda vacia o con un tile que no existe en el TileSet: no hay nada que construir.
                if (tile < 0 || tile >= tileSet.Tiles.Count)
                {
                    informe.skipped++;
                    continue;
                }

                var definicion = tileSet.Tiles[tile];
                var cell = new Vector3Int(x, y, 0);
                if (fondoCaverna != null && definicion.colision == TipoColision.Plataforma)
                {
                    fondosDePlataforma.Add(cell);
                }

                if (definicion.prefab != null)
                {
                    if (contenedorPrefabs == null)
                    {
                        contenedorPrefabs = new GameObject("Prefabs").transform;
                        contenedorPrefabs.SetParent(root, false);
                    }

                    var objeto = InstantiatePrefab(definicion.prefab, contenedorPrefabs);
                    objeto.name = $"{NameOf(definicion)} ({x},{y})";
                    objeto.transform.localPosition = new Vector3(x + 0.5f, y + 0.5f, 0f);
                    informe.prefabs++;
                    continue;
                }

                Tilemap destino;
                switch (definicion.colision)
                {
                    case TipoColision.Solida: destino = suelo; informe.solid++; break;
                    case TipoColision.Plataforma: destino = plataformas; informe.platforms++; break;
                    case TipoColision.Puerta: destino = puertas; informe.doors++; break;
                    default: destino = fondo; informe.background++; break;
                }

                if (rockBorders != null && destino == suelo && tile == rockBorders.Terrain.wall)
                {
                    var variant = rockBorders.Variants[rockBorders.CaveMask(grid, x, y)];
                    if (variant.tile != null)
                    {
                        rockChanges.Add(new TileChangeData(cell, variant.tile, Color.white, variant.rotation));
                        continue;
                    }
                }

                posiciones[destino].Add(cell);
                piezas[destino].Add(tiles[tile]);
            }
        }

        foreach (var par in posiciones)
        {
            par.Key.SetTiles(par.Value.ToArray(), piezas[par.Key].ToArray());
        }

        if (rockChanges.Count > 0)
        {
            suelo.SetTiles(rockChanges.ToArray(), false);
        }

        AddSolidPhysics(suelo);
        AddOneWayPhysics(plataformas);
        AddTriggerPhysics(puertas);

        informe.playerPlaced = TryPlacePlayer(grid, layout, fondo, suelo, plataformas, puertas, playerPrefab, anterior);

        // Añade el decorado después de buscar la posición inicial del jugador.
        if (fondosDePlataforma.Count > 0)
        {
            var piezasDeFondo = new TileBase[fondosDePlataforma.Count];
            System.Array.Fill(piezasDeFondo, fondoCaverna);
            fondo.SetTiles(fondosDePlataforma.ToArray(), piezasDeFondo);
        }
    }

    private static bool HasBuildableTile(MapGrid grid, TileSet tileSet)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int tile = grid.GetTiles(x, y);
                if (tile >= 0 && tile < tileSet.Tiles.Count)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryPlacePlayer(MapGrid grid, Grid layout, Tilemap fondo, Tilemap suelo,
        Tilemap plataformas, Tilemap puertas, PlayerController2D playerPrefab, Transform anterior)
    {
        var root = layout.transform;
        var physics = root.gameObject.scene.GetPhysicsScene2D();
        var capsule = playerPrefab.GetComponent<CapsuleCollider2D>();
        var scale = Vector3.Scale(root.lossyScale, playerPrefab.transform.localScale);
        var size = new Vector2(capsule.size.x * Mathf.Abs(scale.x), capsule.size.y * Mathf.Abs(scale.y));
        var offset = root.TransformVector(Vector3.Scale(capsule.offset, playerPrefab.transform.localScale));
        float angle = root.eulerAngles.z;
        float supportDistance = (size.y + Mathf.Abs(scale.y)) * 0.5f;
        var contactFilter = new ContactFilter2D { useTriggers = false };
        var overlaps = new List<Collider2D>();
        var supports = new List<RaycastHit2D>();
        Vector3? spawn = null;

        Physics2D.SyncTransforms();
        // Prioriza el interior pintado. Un mapa pintado a mano también puede dejar las celdas de aire vacías.
        for (int pass = 0; pass < 2 && !spawn.HasValue; pass++)
        {
            for (int y = 0; y < grid.Height && !spawn.HasValue; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    var cell = new Vector3Int(x, y, 0);
                    if (fondo.HasTile(cell) != (pass == 0) || suelo.HasTile(cell) || plataformas.HasTile(cell) || puertas.HasTile(cell))
                    {
                        continue;
                    }

                    Vector3 position = layout.GetCellCenterWorld(cell);
                    Vector2 center = position + offset;
                    physics.OverlapCapsule(center, size, capsule.direction, angle, contactFilter, overlaps);
                    if (overlaps.Exists(other => anterior == null || !other.transform.IsChildOf(anterior)))
                    {
                        continue;
                    }

                    physics.Raycast(center, Vector2.down, supportDistance, contactFilter, supports);
                    if (supports.Exists(hit => hit.normal.y > 0.6f && hit.collider.transform.IsChildOf(root)))
                    {
                        spawn = position;
                        break;
                    }
                }
            }
        }

        if (!spawn.HasValue)
        {
            return false;
        }

        var player = InstantiatePrefab(playerPrefab.gameObject, root).GetComponent<PlayerController2D>();
        player.transform.position = spawn.Value;
        float minY = Mathf.Min(layout.CellToWorld(Vector3Int.zero).y,
            layout.CellToWorld(new Vector3Int(grid.Width, 0, 0)).y,
            layout.CellToWorld(new Vector3Int(0, grid.Height, 0)).y,
            layout.CellToWorld(new Vector3Int(grid.Width, grid.Height, 0)).y);
        player.SetFallLimit(minY - 3f);
        PrefabUtility.RecordPrefabInstancePropertyModifications(player.transform);
        PrefabUtility.RecordPrefabInstancePropertyModifications(player);
        return true;
    }

    // Enfoca la vista de escena en el mapa construido (en 2D, de lado) y lo deja seleccionado.
    public static void ShowInSceneView(MapGridComponent target, Transform raiz)
    {
        var grid = target.Grid;
        var centroLocal = new Vector3(grid.Width / 2f, grid.Height / 2f, 0f);
        var limites = new Bounds(raiz.TransformPoint(centroLocal), new Vector3(grid.Width, grid.Height, 1f));

        Selection.activeGameObject = raiz.gameObject;

        var vista = SceneView.lastActiveSceneView;
        if (vista == null)
        {
            vista = EditorWindow.GetWindow<SceneView>();
        }

        vista.in2DMode = true;
        vista.Frame(limites, false);
        vista.Show();
    }

    // ---------- Tilemaps y fisica ----------

    private static Tilemap CreateTilemap(Transform padre, string nombre, int orden)
    {
        var objeto = new GameObject(nombre);
        objeto.transform.SetParent(padre, false);

        var tilemap = objeto.AddComponent<Tilemap>();
        var dibujo = objeto.AddComponent<TilemapRenderer>();
        dibujo.sortingOrder = orden;
        return tilemap;
    }

    // Suelo: colision 2D fusionada y fija. Se usa el contorno (Outlines) y no Polygons: el terreno es estatico, el
    // contorno es lo que hace falta para pisar y chocar, y en la vista de escena se ve solo el borde en vez de
    // un monton de triangulos que cruzan toda la roca.
    private static void AddSolidPhysics(Tilemap tilemap)
    {
        var compuesto = tilemap.gameObject.AddComponent<CompositeCollider2D>();   // agrega tambien su Rigidbody2D
        compuesto.geometryType = CompositeCollider2D.GeometryType.Outlines;
        tilemap.GetComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Static;

        var colisionTiles = tilemap.gameObject.AddComponent<TilemapCollider2D>();
        colisionTiles.compositeOperation = Collider2D.CompositeOperation.Merge;
        colisionTiles.ProcessTilemapChanges();
        compuesto.GenerateGeometry();
    }

    // Plataformas: igual que el suelo, pero de un solo sentido (PlatformEffector2D).
    private static void AddOneWayPhysics(Tilemap tilemap)
    {
        var compuesto = tilemap.gameObject.AddComponent<CompositeCollider2D>();
        compuesto.geometryType = CompositeCollider2D.GeometryType.Outlines;
        tilemap.GetComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Static;

        var colisionTiles = tilemap.gameObject.AddComponent<TilemapCollider2D>();
        colisionTiles.compositeOperation = Collider2D.CompositeOperation.Merge;

        var efecto = tilemap.gameObject.AddComponent<PlatformEffector2D>();
        efecto.useOneWay = true;
        efecto.useOneWayGrouping = true;
        efecto.surfaceArc = 170f;
        compuesto.usedByEffector = true;

        colisionTiles.ProcessTilemapChanges();
        compuesto.GenerateGeometry();
    }

    // Puertas: zona disparadora que no bloquea al personaje.
    private static void AddTriggerPhysics(Tilemap tilemap)
    {
        var colisionTiles = tilemap.gameObject.AddComponent<TilemapCollider2D>();
        colisionTiles.isTrigger = true;
        colisionTiles.ProcessTilemapChanges();
    }

    private static GameObject InstantiatePrefab(GameObject prefab, Transform padre)
    {
        // Un prefab de proyecto se instancia conservando el vinculo; un objeto de escena se copia.
        if (EditorUtility.IsPersistent(prefab))
        {
            return (GameObject)PrefabUtility.InstantiatePrefab(prefab, padre);
        }

        return Object.Instantiate(prefab, padre);
    }

    private static string NameOf(WFCTile definicion)
    {
        return string.IsNullOrEmpty(definicion.nombre) ? definicion.id : definicion.nombre;
    }

    // ---------- Assets generados ----------

    // Un Tile por cada tile del TileSet, guardado como asset: se actualiza al sprite y color actuales y a su tipo de colision.
    private static TileBase[] BuildTileAssets(TileSet tileSet, Sprite cuadrado)
    {
        EnsureFolder("Assets/Generated");
        EnsureFolder(TileFolder);

        var resultado = new TileBase[tileSet.Tiles.Count];

        for (int i = 0; i < resultado.Length; i++)
        {
            var definicion = tileSet.Tiles[i];
            string ruta = $"{TileFolder}/{tileSet.name}_{i}.asset";
            Sprite sprite = definicion.sprite;
            resultado[i] = SaveTile(ruta, sprite != null ? sprite : cuadrado,
                sprite != null ? Color.white : definicion.color,
                definicion.colision == TipoColision.Ninguna ? Tile.ColliderType.None : Tile.ColliderType.Grid);
        }

        return resultado;
    }

    private static RockCaveBorders BuildRockBorders(TileSet tileSet)
    {
        var sprites = tileSet.BordesRocaCaverna;
        if (sprites.unLado == null || !RoomExpander.FineTiles.TryResolve(tileSet, out var terrain, out _))
        {
            return null;
        }

        var borders = new RockCaveBorders(terrain);
        // Los bits y las rotaciones recorren el mismo orden que TileSet.Offsets: norte, este, sur, oeste.
        var patterns = new (int mask, Sprite sprite)[]
        {
            (0b0001, sprites.unLado), (0b0011, sprites.esquina), (0b0101, sprites.opuestos),
            (0b0111, sprites.tresLados), (AllSides, sprites.cuatroLados)
        };

        foreach (var pattern in patterns)
        {
            if (pattern.sprite == null)
            {
                continue;
            }

            var tile = SaveTile($"{TileFolder}/{tileSet.name}_RocaCaverna_{pattern.mask}.asset",
                pattern.sprite, Color.white, Tile.ColliderType.Grid);
            int mask = pattern.mask;
            var rotation = Matrix4x4.identity;
            while (borders.Variants[mask].tile == null)
            {
                borders.Variants[mask] = (tile, rotation);
                mask = ((mask << 1) & AllSides) | (mask >> (CardinalSides - 1));
                rotation *= ClockwiseQuarterTurn;
            }
        }

        return borders;
    }

    private static Tile SaveTile(string path, Sprite sprite, Color color, Tile.ColliderType colliderType)
    {
        var tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
        if (tile == null)
        {
            tile = ScriptableObject.CreateInstance<Tile>();
            AssetDatabase.CreateAsset(tile, path);
        }

        tile.sprite = sprite;
        tile.color = color;
        tile.colliderType = colliderType;
        EditorUtility.SetDirty(tile);
        return tile;
    }

    // Cuadrado blanco de 1 x 1 unidad que se tiñe con el color de cada tile.
    private static Sprite EnsureSquareSprite()
    {
        var existente = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
        if (existente != null)
        {
            return existente;
        }

        EnsureFolder("Assets/Generated");
        EnsureFolder(SpriteFolder);

        const int lado = 16;
        var textura = new Texture2D(lado, lado, TextureFormat.RGBA32, false);
        var pixeles = new Color32[lado * lado];
        for (int i = 0; i < pixeles.Length; i++)
        {
            pixeles[i] = new Color32(255, 255, 255, 255);
        }

        textura.SetPixels32(pixeles);
        string rutaCompleta = Path.Combine(Directory.GetParent(Application.dataPath).FullName, SpritePath);
        File.WriteAllBytes(rutaCompleta, textura.EncodeToPNG());
        Object.DestroyImmediate(textura);

        AssetDatabase.ImportAsset(SpritePath);
        var importador = (TextureImporter)AssetImporter.GetAtPath(SpritePath);
        importador.textureType = TextureImporterType.Sprite;
        importador.spriteImportMode = SpriteImportMode.Single;
        importador.spritePixelsPerUnit = lado;
        importador.filterMode = FilterMode.Point;
        importador.mipmapEnabled = false;
        importador.textureCompression = TextureImporterCompression.Uncompressed;
        importador.SaveAndReimport();

        return AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
    }

    private static void EnsureFolder(string ruta)
    {
        if (AssetDatabase.IsValidFolder(ruta))
        {
            return;
        }

        string padre = Path.GetDirectoryName(ruta).Replace('\\', '/');
        AssetDatabase.CreateFolder(padre, Path.GetFileName(ruta));
    }
}

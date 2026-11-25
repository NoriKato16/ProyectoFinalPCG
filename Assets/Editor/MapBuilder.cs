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
 *   Fondo        tiles sin colision (cielo, cavernas, agua)        solo se ven
 *   Suelo        tiles solidos (roca, hierba)                      colision 2D fusionada en una sola forma
 *   Plataformas  tiles de un solo sentido                          se pueden subir desde abajo y pisar desde arriba
 *   Puertas      tiles de puerta                                   zona disparadora (trigger): no bloquea
 *
 * Un Tilemap con CompositeCollider2D fusiona las celdas vecinas en una sola forma: el personaje no se
 * "engancha" en las uniones entre cuadros, como pasaria con un collider por celda.
 *
 * Si un tile tiene PREFAB asignado en el TileSet, en su lugar se instancia el prefab (con su propia fisica).
 * Si tiene SPRITE, se usa; si no, un cuadrado del color del tile (prototipado rapido).
 *
 * Todo cuelga de un objeto "Mapa construido", hijo del mapa de la escena. Al construir de nuevo se borra y se
 * rehace entero, asi que nunca se acumulan copias. Las regiones (colores de la herramienta) NO se construyen.
 */
public static class MapBuilder
{
    public const string RootName = "Mapa construido";

    private const string TileFolder = "Assets/Generated/Tiles";
    private const string SpriteFolder = "Assets/Generated/Sprites";
    private const string SpritePath = SpriteFolder + "/Cuadrado.png";

    public class BuildReport
    {
        public int solid;
        public int platforms;
        public int doors;
        public int background;
        public int prefabs;
        public int skipped;
        public int Total => solid + platforms + doors + background + prefabs;
    }

    public static Transform FindBuilt(MapGridComponent target)
    {
        return target == null ? null : target.transform.Find(RootName);
    }

    public static BuildReport Build(MapGridComponent target, TileSet tileSet)
    {
        var informe = new BuildReport();
        var grid = target.Grid;

        var cuadrado = EnsureSquareSprite();
        var tiles = BuildTileAssets(tileSet, cuadrado);

        var anterior = FindBuilt(target);
        if (anterior != null)
        {
            Undo.DestroyObjectImmediate(anterior.gameObject);
        }

        var raiz = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(raiz, "Construir mapa");
        Undo.SetTransformParent(raiz.transform, target.transform, "Construir mapa");
        raiz.transform.localPosition = Vector3.zero;
        raiz.transform.localRotation = Quaternion.identity;
        raiz.transform.localScale = Vector3.one;
        raiz.AddComponent<Grid>();

        var fondo = CreateTilemap(raiz.transform, "Fondo", 0);
        var suelo = CreateTilemap(raiz.transform, "Suelo", 1);
        var plataformas = CreateTilemap(raiz.transform, "Plataformas", 2);
        var puertas = CreateTilemap(raiz.transform, "Puertas", 3);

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

                if (definicion.prefab != null)
                {
                    if (contenedorPrefabs == null)
                    {
                        contenedorPrefabs = new GameObject("Prefabs").transform;
                        contenedorPrefabs.SetParent(raiz.transform, false);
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

                posiciones[destino].Add(new Vector3Int(x, y, 0));
                piezas[destino].Add(tiles[tile]);
            }
        }

        foreach (var par in posiciones)
        {
            par.Key.SetTiles(par.Value.ToArray(), piezas[par.Key].ToArray());
        }

        AddSolidPhysics(suelo);
        AddOneWayPhysics(plataformas);
        AddTriggerPhysics(puertas);

        return informe;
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
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(ruta);

            if (tile == null)
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                AssetDatabase.CreateAsset(tile, ruta);
            }

            tile.sprite = definicion.sprite != null ? definicion.sprite : cuadrado;
            tile.color = definicion.sprite != null ? Color.white : definicion.color;
            tile.colliderType = definicion.colision == TipoColision.Ninguna ? Tile.ColliderType.None : Tile.ColliderType.Grid;
            EditorUtility.SetDirty(tile);
            resultado[i] = tile;
        }

        AssetDatabase.SaveAssets();
        return resultado;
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

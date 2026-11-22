using System.Collections.Generic;
using System.IO;
using Laboratorios.Lab10.WaveFunctionCollapse;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

public class MetroidvaniaToolWindow : EditorWindow
{
    private const string UiFolder = "Assets/Editor/UI/";
    private static readonly string[] PanelNames = { "normal-panel", "assisted-panel", "tiles-panel" };

    // Color de un tile que existe en el mapa pero no en el TileSet actual (señal de "tile sin definir").
    private static readonly Color UndefinedTileColor = new Color(0.75f, 0.2f, 0.75f);

    [SerializeField] private MapGridComponent target;
    private VisualElement gridElement;

    private readonly List<Button> paletteButtons = new List<Button>();
    private int selectedTile = 0;
    private bool painting;
    private int strokeUndoGroup;

    [MenuItem("PCG/Herramienta Metroidvania")]
    public static void Open()
    {
        var window = GetWindow<MetroidvaniaToolWindow>();
        window.titleContent = new GUIContent("Metroidvania Tool");
        window.minSize = new Vector2(900, 560);
    }

    private void OnEnable()
    {
        Undo.undoRedoPerformed += OnUndoRedo;
    }

    private void OnDisable()
    {
        Undo.undoRedoPerformed -= OnUndoRedo;
    }

    // Al volver a la ventana (por ejemplo tras editar el TileSet en el Inspector) se redibuja con los datos actuales.
    private void OnFocus()
    {
        if (gridElement == null)
        {
            return;
        }

        RebuildPalette();
        RefreshGrid();
    }

    private void CreateGUI()
    {
        var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UiFolder + "MetroidvaniaToolWindow.uxml");
        var uss = AssetDatabase.LoadAssetAtPath<StyleSheet>(UiFolder + "MetroidvaniaToolWindow.uss");

        if (uxml == null || uss == null)
        {
            rootVisualElement.Add(new Label("No se encontraron el UXML/USS en " + UiFolder));
            return;
        }

        uxml.CloneTree(rootVisualElement);
        rootVisualElement.styleSheets.Add(uss);

        var tileSetField = rootVisualElement.Q<ObjectField>("tileset-field");
        tileSetField.objectType = typeof(TileSet);

        gridElement = rootVisualElement.Q<VisualElement>("grid");

        if (target == null)
        {
            target = FindAnyObjectByType<MapGridComponent>();
        }

        if (target != null)
        {
            tileSetField.SetValueWithoutNotify(target.TileSetActivo);
        }
        tileSetField.RegisterValueChangedCallback(evt => OnTileSetChanged(evt.newValue as TileSet));

        RebuildPalette();
        RefreshGrid();

        rootVisualElement.Q<Button>("new-map-button").clicked += NewMap;
        rootVisualElement.Q<Button>("save-button").clicked += SaveMap;
        rootVisualElement.Q<Button>("generate-button").clicked += GenerateMap;
        rootVisualElement.Q<Button>("palette-erase").clicked += () => SelectTile(MapGrid.Vacio);

        rootVisualElement.Q<Button>("load-tiles-button").clicked += LoadTrainingMatrix;
        rootVisualElement.Q<Button>("load-matrix-button").clicked += LoadTrainingMatrix;
        rootVisualElement.Q<Button>("identify-tiles-button").clicked += ShowTilesPanel;

        foreach (var nombre in new[] { "design-button", "build-button", "view-scene-button" })
        {
            rootVisualElement.Q<Button>(nombre).clicked += () => SetStatus("Esta función todavía no está disponible.");
        }

        var algoritmoField = rootVisualElement.Q<DropdownField>("algorithm-field");
        algoritmoField.choices = new List<string> { "WFC", "Markov" };
        algoritmoField.index = 0;

        var vecindarioField = rootVisualElement.Q<DropdownField>("neighborhood-field");
        vecindarioField.choices = new List<string> { "Cardinal (4)", "Moore (8)" };
        vecindarioField.index = 0;

        algoritmoField.RegisterValueChangedCallback(evt =>
        {
            bool usaWfc = evt.newValue == "WFC";
            vecindarioField.EnableInClassList("hidden", !usaWfc);
            rootVisualElement.Q<IntegerField>("backtracks-field").EnableInClassList("hidden", !usaWfc);
            rootVisualElement.Q<Button>("generate-button").text = "Generar con " + evt.newValue;
        });

        rootVisualElement.Q<Button>("mode-normal").clicked += () => ShowPanel("normal-panel");
        rootVisualElement.Q<Button>("mode-assisted").clicked += () => ShowPanel("assisted-panel");
        ShowPanel("normal-panel");

        gridElement.RegisterCallback<PointerDownEvent>(OnGridPointerDown);
        gridElement.RegisterCallback<PointerMoveEvent>(OnGridPointerMove);
    }

    // El TileSet que manda es el del campo de la barra; si está vacío se usa el guardado en el mapa.
    private TileSet CurrentTileSet()
    {
        var campo = rootVisualElement.Q<ObjectField>("tileset-field");
        var delCampo = campo != null ? campo.value as TileSet : null;

        if (delCampo != null)
        {
            return delCampo;
        }

        return target != null ? target.TileSetActivo : null;
    }

    // Un boton por cada tile del TileSet: nombre y color salen de los datos, no del codigo.
    private void RebuildPalette()
    {
        var palette = rootVisualElement.Q<VisualElement>("palette");
        palette.Clear();
        paletteButtons.Clear();

        var tileSet = CurrentTileSet();

        if (tileSet == null)
        {
            var aviso = new Label("Asigná un TileSet para ver sus tiles.");
            aviso.AddToClassList("hint");
            palette.Add(aviso);
        }
        else
        {
            for (int i = 0; i < tileSet.Tiles.Count; i++)
            {
                int tile = i;
                var definicion = tileSet.Tiles[i];

                var boton = new Button(() => SelectTile(tile));
                boton.text = string.IsNullOrEmpty(definicion.nombre) ? definicion.id : definicion.nombre;
                boton.AddToClassList("palette-button");
                boton.style.backgroundColor = definicion.color;
                boton.style.color = TextColorFor(definicion.color);

                palette.Add(boton);
                paletteButtons.Add(boton);
            }
        }

        bool seleccionValida = selectedTile == MapGrid.Vacio || (selectedTile >= 0 && selectedTile < paletteButtons.Count);
        SelectTile(seleccionValida ? selectedTile : (paletteButtons.Count > 0 ? 0 : MapGrid.Vacio));
    }

    // Texto claro u oscuro segun la luminosidad del fondo, para que siempre se lea.
    private static Color TextColorFor(Color fondo)
    {
        float luminancia = 0.299f * fondo.r + 0.587f * fondo.g + 0.114f * fondo.b;
        return luminancia > 0.55f ? new Color(0.06f, 0.08f, 0.10f) : Color.white;
    }

    // Colorea una celda: vacio (-1) usa el estilo del USS; un tile usa el color de su definicion.
    private static void ApplyTileStyle(VisualElement celda, int tile, TileSet tileSet)
    {
        celda.EnableInClassList("tile--vacio", tile < 0);

        if (tile < 0)
        {
            celda.style.backgroundColor = StyleKeyword.Null;
            return;
        }

        bool definido = tileSet != null && tile < tileSet.Tiles.Count;
        celda.style.backgroundColor = definido ? tileSet.Tiles[tile].color : UndefinedTileColor;
    }

    private void RefreshGrid()
    {
        gridElement.Clear();

        if (target == null)
        {
            var mensaje = new Label("Crea un mapa con 'Nuevo mapa'");
            mensaje.AddToClassList("hint");
            gridElement.Add(mensaje);
            return;
        }

        var tileSet = CurrentTileSet();
        var grid = target.Grid;

        for (int y = grid.Height - 1; y >= 0; y--)
        {
            var fila = new VisualElement();
            fila.AddToClassList("grid-row");

            for (int x = 0; x < grid.Width; x++)
            {
                var celda = new VisualElement();
                celda.AddToClassList("cell");
                ApplyTileStyle(celda, grid.GetTiles(x, y), tileSet);
                celda.userData = new Vector2Int(x, y);
                fila.Add(celda);
            }

            gridElement.Add(fila);
        }
    }

    private void NewMap()
    {
        int w = rootVisualElement.Q<IntegerField>("width-field").value;
        int h = rootVisualElement.Q<IntegerField>("height-field").value;

        if (w < 1 || h < 1 || w > 128 || h > 128 || w * h > 4096)
        {
            SetStatus("Tamaño inválido (máx. 128 y 4096 celdas)", true);
            return;
        }

        if (target == null)
        {
            var go = new GameObject("Mapa Metroidvania");
            Undo.RegisterCreatedObjectUndo(go, "Crear mapa");
            target = go.AddComponent<MapGridComponent>();
        }

        Undo.RecordObject(target, "Nuevo mapa");
        target.Inicializar(w, h);
        target.AsignarTileSet(rootVisualElement.Q<ObjectField>("tileset-field").value as TileSet);
        EditorUtility.SetDirty(target);

        RefreshGrid();
        SetStatus("Mapa creado: " + w + " x " + h);
    }

    // Recuerda el TileSet elegido dentro del mapa de la escena, para que sobreviva al cerrar Unity.
    private void OnTileSetChanged(TileSet tileSet)
    {
        if (target != null)
        {
            Undo.RecordObject(target, "Asignar TileSet");
            target.AsignarTileSet(tileSet);
            EditorUtility.SetDirty(target);
        }

        RebuildPalette();
        RefreshGrid();
    }

    // El asistente rellena las celdas VACIAS; lo ya pintado queda como contexto fijo.
    private void GenerateMap()
    {
        if (target == null)
        {
            SetStatus("Primero crea un mapa con 'Nuevo mapa'.", true);
            return;
        }

        var tileSet = CurrentTileSet();
        if (tileSet == null)
        {
            SetStatus("Asigna un TileSet en la barra superior.", true);
            return;
        }

        if (!tileSet.HasSample)
        {
            SetStatus("El TileSet no tiene una matriz de entrenamiento aprendida.", true);
            return;
        }

        var grid = target.Grid;
        var mask = new bool[grid.Width, grid.Height];
        int vacias = 0;

        for (int x = 0; x < grid.Width; x++)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                if (grid.GetTiles(x, y) == MapGrid.Vacio)
                {
                    mask[x, y] = true;
                    vacias++;
                }
            }
        }

        if (vacias == 0)
        {
            SetStatus("No hay celdas vacías que generar.", true);
            return;
        }

        int semilla = rootVisualElement.Q<IntegerField>("seed-field").value;
        if (semilla == 0)
        {
            semilla = System.Environment.TickCount;
        }

        string algoritmo = rootVisualElement.Q<DropdownField>("algorithm-field").value;
        IRegionGenerator generador;
        if (algoritmo == "Markov")
        {
            generador = new MarkovRegionGenerator();
        }
        else
        {
            var vecindario = rootVisualElement.Q<DropdownField>("neighborhood-field").index == 1
                ? WFCNeighborhood.Moore
                : WFCNeighborhood.Cardinal;
            int maxRetrocesos = Mathf.Max(0, rootVisualElement.Q<IntegerField>("backtracks-field").value);
            generador = new WFCRegionGenerator(vecindario, maxRetrocesos);
        }

        Undo.RecordObject(target, "Generar con " + algoritmo);
        var resultado = generador.GenerateRegion(grid, mask, tileSet, semilla);

        if (!resultado.Success)
        {
            SetStatus(resultado.Message, true);
            return;
        }

        target.SincronizarAntes();
        EditorUtility.SetDirty(target);
        RefreshGrid();
        string estadisticas = algoritmo == "WFC"
            ? $", {resultado.Observations} observaciones, {resultado.Backtracks} retrocesos"
            : "";
        SetStatus($"{algoritmo}: {vacias} celdas generadas{estadisticas} (semilla {semilla}).");
    }

    private void SetStatus(string texto, bool esError = false)
    {
        var status = rootVisualElement.Q<Label>("status-label");
        status.text = texto;
        status.EnableInClassList("status-label--error", esError);
    }

    // Muestra uno de los paneles del recuadro inferior (pincel, asistente o tiles) y marca la pestaña activa.
    private void ShowPanel(string panelName)
    {
        foreach (var nombre in PanelNames)
        {
            rootVisualElement.Q<VisualElement>(nombre).EnableInClassList("hidden", nombre != panelName);
        }

        rootVisualElement.Q<Button>("mode-normal").EnableInClassList("mode-button--active", panelName == "normal-panel");
        rootVisualElement.Q<Button>("mode-assisted").EnableInClassList("mode-button--active", panelName == "assisted-panel");
    }

    // "Identificar Tiles": muestra el Inspector del TileSet dentro de la ventana para editar nombre, color, prefab y si es transitable.
    private void ShowTilesPanel()
    {
        var contenedor = rootVisualElement.Q<VisualElement>("tiles-inspector");
        contenedor.Clear();

        var tileSet = CurrentTileSet();

        if (tileSet == null)
        {
            var aviso = new Label("Asigná un TileSet en la barra superior para editar sus tiles.");
            aviso.AddToClassList("hint");
            contenedor.Add(aviso);
        }
        else
        {
            contenedor.Add(new InspectorElement(tileSet));
            contenedor.TrackSerializedObjectValue(new SerializedObject(tileSet), _ =>
            {
                RebuildPalette();
                RefreshGrid();
            });
        }

        ShowPanel("tiles-panel");
    }

    // "Cargar Tiles": elige un .txt/.csv, comprueba que sea valido para este TileSet y lo asigna como matriz de entrenamiento.
    private void LoadTrainingMatrix()
    {
        var tileSet = CurrentTileSet();

        if (tileSet == null)
        {
            SetStatus("Asigná un TileSet en la barra superior antes de cargar una matriz.", true);
            return;
        }

        string origen = EditorUtility.OpenFilePanel("Matriz de entrenamiento", "", "txt,csv");
        if (string.IsNullOrEmpty(origen))
        {
            return;
        }

        try
        {
            tileSet.Learn(File.ReadAllText(origen));
        }
        catch (System.FormatException ex)
        {
            SetStatus("Matriz inválida: " + ex.Message, true);
            return;
        }

        string raizAssets = Application.dataPath;
        string destino;

        if (origen.StartsWith(raizAssets))
        {
            destino = "Assets" + origen.Substring(raizAssets.Length);
        }
        else
        {
            Directory.CreateDirectory(Path.Combine(raizAssets, "TrainingData"));
            destino = "Assets/TrainingData/" + Path.GetFileName(origen);
            File.Copy(origen, Path.Combine(Directory.GetParent(raizAssets).FullName, destino), true);
            AssetDatabase.ImportAsset(destino);
        }

        var serializado = new SerializedObject(tileSet);
        serializado.FindProperty("matrizEntrenamiento").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(destino);
        serializado.ApplyModifiedProperties();
        EditorUtility.SetDirty(tileSet);

        SetStatus("Matriz cargada: " + tileSet.Width + " x " + tileSet.Height + ".");
    }

    // Copia el mapa al respaldo serializado y guarda las escenas abiertas y los assets modificados en disco.
    private void SaveMap()
    {
        if (target != null)
        {
            target.SincronizarAntes();
            EditorUtility.SetDirty(target);
        }

        AssetDatabase.SaveAssets();
        bool guardado = EditorSceneManager.SaveOpenScenes();
        SetStatus(guardado ? "Escena guardada." : "No se pudo guardar la escena.", !guardado);
    }

    private void SelectTile(int tile)
    {
        selectedTile = tile;

        for (int i = 0; i < paletteButtons.Count; i++)
        {
            paletteButtons[i].EnableInClassList("palette-button--selected", i == tile);
        }

        rootVisualElement.Q<Button>("palette-erase")
            .EnableInClassList("palette-button--selected", tile == MapGrid.Vacio);
    }

    private void OnGridPointerDown(PointerDownEvent evt)
    {
        if (evt.button != 0)
        {
            return;
        }

        painting = true;
        Undo.IncrementCurrentGroup();
        strokeUndoGroup = Undo.GetCurrentGroup();
        PaintCell(evt.target as VisualElement);
    }

    private void OnGridPointerMove(PointerMoveEvent evt)
    {
        var celda = evt.target as VisualElement;
        ShowCellPosition(celda);

        if ((evt.pressedButtons & 1) == 0)
        {
            painting = false;
            return;
        }

        if (painting)
        {
            PaintCell(celda);
        }
    }

    private void ShowCellPosition(VisualElement celda)
    {
        if (celda != null && celda.userData is Vector2Int pos)
        {
            rootVisualElement.Q<Label>("cell-label").text = "Celda: (" + pos.x + ", " + pos.y + ")";
        }
    }

    private void PaintCell(VisualElement celda)
    {
        if (target == null || celda == null || !(celda.userData is Vector2Int))
        {
            return;
        }

        var pos = (Vector2Int)celda.userData;
        int anterior = target.Grid.GetTiles(pos.x, pos.y);

        if (anterior == selectedTile)
        {
            return;
        }

        Undo.RecordObject(target, "Pintar");
        target.Grid.SetTiles(pos.x, pos.y, selectedTile);
        target.SincronizarAntes();
        EditorUtility.SetDirty(target);
        Undo.CollapseUndoOperations(strokeUndoGroup);

        ApplyTileStyle(celda, selectedTile, CurrentTileSet());
    }

    private void OnUndoRedo()
    {
        if (target != null)
        {
            target.Recargar();
        }

        if (gridElement != null)
        {
            RefreshGrid();
        }
    }
}

using System.Collections.Generic;
using Laboratorios.Lab10.WaveFunctionCollapse;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

public class MetroidvaniaToolWindow : EditorWindow
{
    private const string UiFolder = "Assets/Editor/UI/";

    // Cielo = 0, hierba = 1, roca = 2, caverna = 3, agua = 4. MapGrid.Vacio (-1) = sin pintar.
    private static readonly string[] TileClasses = { "cielo", "hierba", "roca", "caverna", "agua" };

    [SerializeField] private MapGridComponent target;
    private VisualElement gridElement;

    private int selectedTile = 1;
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

        RefreshGrid();

        rootVisualElement.Q<Button>("new-map-button").clicked += NewMap;
        rootVisualElement.Q<Button>("save-button").clicked += SaveMap;
        rootVisualElement.Q<Button>("generate-button").clicked += GenerateMap;

        var vecindarioField = rootVisualElement.Q<DropdownField>("neighborhood-field");
        vecindarioField.choices = new List<string> { "Cardinal (4)", "Moore (8)" };
        vecindarioField.index = 0;

        rootVisualElement.Q<Button>("mode-normal").clicked += () => SetMode(false);
        rootVisualElement.Q<Button>("mode-assisted").clicked += () => SetMode(true);
        SetMode(false);

        for (int i = 0; i < TileClasses.Length; i++)
        {
            int tile = i;
            rootVisualElement.Q<Button>("palette-" + tile).clicked += () => SelectTile(tile);
        }
        rootVisualElement.Q<Button>("palette-erase").clicked += () => SelectTile(MapGrid.Vacio);
        SelectTile(1);

        gridElement.RegisterCallback<PointerDownEvent>(OnGridPointerDown);
        gridElement.RegisterCallback<PointerMoveEvent>(OnGridPointerMove);
    }

    // Traduce un tile a su clase de color del USS. Cualquier valor fuera de rango se muestra como vacío.
    private static string ClaseDeTile(int tile)
    {
        if (tile < 0 || tile >= TileClasses.Length)
        {
            return "tile--vacio";
        }
        return "tile--" + TileClasses[tile];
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

        var grid = target.Grid;
        for (int y = grid.Height - 1; y >= 0; y--)
        {
            var fila = new VisualElement();
            fila.AddToClassList("grid-row");

            for (int x = 0; x < grid.Width; x++)
            {
                var celda = new VisualElement();
                celda.AddToClassList("cell");
                celda.AddToClassList(ClaseDeTile(grid.GetTiles(x, y)));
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
        if (target == null)
        {
            return;
        }

        Undo.RecordObject(target, "Asignar TileSet");
        target.AsignarTileSet(tileSet);
        EditorUtility.SetDirty(target);
    }

    // El asistente rellena las celdas VACIAS; lo ya pintado queda como contexto fijo.
    private void GenerateMap()
    {
        if (target == null)
        {
            SetStatus("Primero crea un mapa con 'Nuevo mapa'.", true);
            return;
        }

        var tileSet = rootVisualElement.Q<ObjectField>("tileset-field").value as TileSet;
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

        var vecindario = rootVisualElement.Q<DropdownField>("neighborhood-field").index == 1
            ? WFCNeighborhood.Moore
            : WFCNeighborhood.Cardinal;

        int semilla = rootVisualElement.Q<IntegerField>("seed-field").value;
        if (semilla == 0)
        {
            semilla = System.Environment.TickCount;
        }

        int maxRetrocesos = Mathf.Max(0, rootVisualElement.Q<IntegerField>("backtracks-field").value);

        Undo.RecordObject(target, "Generar con WFC");
        var resultado = new WFCRegionGenerator(vecindario, maxRetrocesos).GenerateRegion(grid, mask, tileSet, semilla);

        if (!resultado.Success)
        {
            SetStatus(resultado.Message, true);
            return;
        }

        target.SincronizarAntes();
        EditorUtility.SetDirty(target);
        RefreshGrid();
        SetStatus("Generado: " + vacias + " celdas, " + resultado.Observations + " observaciones, " + resultado.Backtracks + " retrocesos (semilla " + semilla + ").");
    }

    private void SetStatus(string texto, bool esError = false)
    {
        var status = rootVisualElement.Q<Label>("status-label");
        status.text = texto;
        status.EnableInClassList("status-label--error", esError);
    }

    // Alterna entre el panel del diseñador (pincel) y el del asistente (parámetros y Generar).
    private void SetMode(bool asistido)
    {
        rootVisualElement.Q<VisualElement>("normal-panel").EnableInClassList("hidden", asistido);
        rootVisualElement.Q<VisualElement>("assisted-panel").EnableInClassList("hidden", !asistido);
        rootVisualElement.Q<Button>("mode-normal").EnableInClassList("mode-button--active", !asistido);
        rootVisualElement.Q<Button>("mode-assisted").EnableInClassList("mode-button--active", asistido);
    }

    // Copia el mapa al respaldo serializado y guarda las escenas abiertas en disco.
    private void SaveMap()
    {
        if (target != null)
        {
            target.SincronizarAntes();
            EditorUtility.SetDirty(target);
        }

        bool guardado = EditorSceneManager.SaveOpenScenes();
        SetStatus(guardado ? "Escena guardada." : "No se pudo guardar la escena.", !guardado);
    }

    private void SelectTile(int tile)
    {
        selectedTile = tile;

        for (int i = 0; i < TileClasses.Length; i++)
        {
            rootVisualElement.Q<Button>("palette-" + i)
                .EnableInClassList("palette-button--selected", i == tile);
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

        celda.RemoveFromClassList(ClaseDeTile(anterior));
        celda.AddToClassList(ClaseDeTile(selectedTile));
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

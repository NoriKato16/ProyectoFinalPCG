using System;
using System.Collections.Generic;
using System.IO;
using Laboratorios.Lab10.WaveFunctionCollapse;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

/*
 * Ventana de la herramienta. El mapa tiene dos niveles (ver RoomExpander):
 *   - Salas (macro): lo que el asistente genera y donde viven las regiones y las protecciones.
 *   - Tiles (fino): lo que se ve en la grilla, se retoca a mano y se construye en la escena.
 *
 * Pestaña Normal: pincel de tiles. Pestaña Asistido: regiones, selección de salas, dibujo del esqueleto,
 * protección y generación con propuestas.
 */
public class MetroidvaniaToolWindow : EditorWindow
{
    private const string UiFolder = "Assets/Editor/UI/";
    private const string DefaultTilesPath = "Assets/MetroidVaniaTileSet.asset";
    private const string DefaultSalasPath = "Assets/SalasTileSet.asset";
    private static readonly string[] PanelNames = { "normal-panel", "assisted-panel", "tiles-panel" };

    // Color de un tile que existe en el mapa pero no en el TileSet actual (señal de "tile sin definir").
    private static readonly Color UndefinedTileColor = new Color(0.75f, 0.2f, 0.75f);

    // Colores que se reparten a las regiones nuevas.
    private static readonly Color[] RegionPalette =
    {
        new Color(0.91f, 0.30f, 0.30f), new Color(0.25f, 0.65f, 0.95f), new Color(0.35f, 0.80f, 0.40f), new Color(0.97f, 0.75f, 0.20f),
        new Color(0.70f, 0.40f, 0.90f), new Color(0.98f, 0.50f, 0.20f), new Color(0.25f, 0.85f, 0.80f), new Color(0.95f, 0.45f, 0.70f)
    };

    private enum AssistTool { Select, Sketch }

    [SerializeField] private MapGridComponent target;
    private VisualElement gridElement;

    private readonly List<Button> paletteButtons = new List<Button>();
    private readonly List<Button> sketchButtons = new List<Button>();
    private int selectedTile = 0;
    private int sketchTile = 1;
    private bool painting;
    private bool sketching;
    private int strokeUndoGroup;

    // Propuesta pendiente del asistente (no se guarda: si se recompila, se descarta y el mapa sigue intacto).
    private ProposalSet pending;
    private Proposal selectedProposal;
    private bool[,] pendingMask;   // salas que la propuesta cambiaria

    private string currentPanel = "normal-panel";
    private AssistTool assistTool = AssistTool.Select;
    private VisualElement[,] cellElements;

    // Seleccion de salas (en coordenadas de la grilla de salas) y region activa.
    private bool selecting;
    private bool hasSelection;
    private Vector2Int selectionStart;
    private Vector2Int selectionEnd;
    private int activeRegionId;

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

    // Al volver a la ventana (por ejemplo tras editar un TileSet en el Inspector) se redibuja con los datos actuales.
    private void OnFocus()
    {
        if (gridElement == null)
        {
            return;
        }

        RebuildPalette();
        RebuildSketchPalette();
        RebuildRegionList();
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
        var salasField = rootVisualElement.Q<ObjectField>("salas-field");
        salasField.objectType = typeof(TileSet);

        gridElement = rootVisualElement.Q<VisualElement>("grid");

        if (target == null)
        {
            target = FindAnyObjectByType<MapGridComponent>();
        }

        if (target != null)
        {
            tileSetField.SetValueWithoutNotify(target.TileSetActivo);
            salasField.SetValueWithoutNotify(target.SalasTileSet);
        }

        tileSetField.RegisterValueChangedCallback(evt => OnTileSetsChanged());
        salasField.RegisterValueChangedCallback(evt => OnTileSetsChanged());

        rootVisualElement.Q<Button>("new-map-button").clicked += NewMap;
        rootVisualElement.Q<Button>("save-button").clicked += SaveMap;
        rootVisualElement.Q<Button>("palette-erase").clicked += () => SelectTile(MapGrid.Vacio);
        rootVisualElement.Q<Button>("sketch-erase").clicked += () => SelectSketch(MapGrid.Vacio);

        rootVisualElement.Q<Button>("identify-tiles-button").clicked += ShowTilesPanel;
        rootVisualElement.Q<Button>("build-button").clicked += BuildMap;
        rootVisualElement.Q<Button>("view-scene-button").clicked += ViewInScene;
        rootVisualElement.Q<Button>("load-matrix-button").clicked += LoadTrainingMatrix;
        rootVisualElement.Q<Button>("export-matrix-button").clicked += ExportMatrix;

        // Regiones y seleccion
        rootVisualElement.Q<Button>("new-region-button").clicked += NewRegion;
        rootVisualElement.Q<Button>("assign-region-button").clicked += AssignSelection;
        rootVisualElement.Q<Button>("unassign-region-button").clicked += UnassignSelection;
        rootVisualElement.Q<Button>("delete-region-button").clicked += DeleteRegion;
        rootVisualElement.Q<Button>("protect-button").clicked += () => SetSelectionLock(true);
        rootVisualElement.Q<Button>("unprotect-button").clicked += () => SetSelectionLock(false);
        rootVisualElement.Q<TextField>("region-name-field").RegisterValueChangedCallback(evt => OnRegionNameChanged(evt.newValue));
        rootVisualElement.Q<ColorField>("region-color-field").RegisterValueChangedCallback(evt => OnRegionColorChanged(evt.newValue));
        rootVisualElement.Q<Button>("tool-select-button").clicked += () => SetAssistTool(AssistTool.Select);
        rootVisualElement.Q<Button>("tool-sketch-button").clicked += () => SetAssistTool(AssistTool.Sketch);

        // Asistente
        rootVisualElement.Q<Button>("generate-button").clicked += GenerateProposals;
        rootVisualElement.Q<Button>("accept-button").clicked += AcceptProposal;
        rootVisualElement.Q<Button>("reject-button").clicked += RejectProposal;

        foreach (var nombre in new[] { "weight-connectivity", "weight-coverage", "weight-cleanliness" })
        {
            rootVisualElement.Q<Slider>(nombre).RegisterValueChangedCallback(_ => OnWeightsChanged());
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

        RebuildPalette();
        RebuildSketchPalette();
        RebuildRegionList();
        RefreshGrid();
        ShowPanel("normal-panel");
        UpdateSelectionLabel();

        gridElement.RegisterCallback<PointerDownEvent>(OnGridPointerDown);
        gridElement.RegisterCallback<PointerMoveEvent>(OnGridPointerMove);
    }

    // ---------- TileSets ----------

    // El TileSet de tiles que manda es el del campo de la barra; si está vacío se usa el guardado en el mapa.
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

    private TileSet CurrentSalasTileSet()
    {
        var campo = rootVisualElement.Q<ObjectField>("salas-field");
        var delCampo = campo != null ? campo.value as TileSet : null;

        if (delCampo != null)
        {
            return delCampo;
        }

        return target != null ? target.SalasTileSet : null;
    }

    // Si se cambia algún TileSet, se recuerda en el mapa de la escena y se redibuja todo.
    private void OnTileSetsChanged()
    {
        // Los puntajes de una propuesta pendiente dependen de los TileSets: se descarta.
        ClearProposal();

        if (target != null)
        {
            Undo.RecordObject(target, "Asignar TileSets");
            target.AsignarTileSet(rootVisualElement.Q<ObjectField>("tileset-field").value as TileSet);
            target.AsignarSalas(rootVisualElement.Q<ObjectField>("salas-field").value as TileSet);
            EditorUtility.SetDirty(target);
        }

        RebuildPalette();
        RebuildSketchPalette();
        RefreshGrid();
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
            var aviso = new Label("Asigna un TileSet de tiles para ver sus tiles.");
            aviso.AddToClassList("hint");
            palette.Add(aviso);
        }
        else
        {
            for (int i = 0; i < tileSet.Tiles.Count; i++)
            {
                int tile = i;
                paletteButtons.Add(AddTileButton(palette, tileSet.Tiles[i], () => SelectTile(tile)));
            }
        }

        bool seleccionValida = selectedTile == MapGrid.Vacio || (selectedTile >= 0 && selectedTile < paletteButtons.Count);
        SelectTile(seleccionValida ? selectedTile : (paletteButtons.Count > 0 ? 0 : MapGrid.Vacio));
    }

    // Paleta de tipos de sala (para dibujar el esqueleto a mano).
    private void RebuildSketchPalette()
    {
        var contenedor = rootVisualElement.Q<VisualElement>("sketch-tiles");
        contenedor.Clear();
        sketchButtons.Clear();

        var salas = CurrentSalasTileSet();

        if (salas == null)
        {
            var aviso = new Label("Asigna un TileSet de salas para dibujar salas.");
            aviso.AddToClassList("hint");
            contenedor.Add(aviso);
        }
        else
        {
            for (int i = 0; i < salas.Tiles.Count; i++)
            {
                int tipo = i;
                sketchButtons.Add(AddTileButton(contenedor, salas.Tiles[i], () => SelectSketch(tipo)));
            }
        }

        bool valida = sketchTile == MapGrid.Vacio || (sketchTile >= 0 && sketchTile < sketchButtons.Count);
        SelectSketch(valida ? sketchTile : (sketchButtons.Count > 0 ? 0 : MapGrid.Vacio));
    }

    private static Button AddTileButton(VisualElement contenedor, WFCTile definicion, Action alHacerClic)
    {
        var boton = new Button(alHacerClic);
        boton.text = string.IsNullOrEmpty(definicion.nombre) ? definicion.id : definicion.nombre;
        boton.AddToClassList("palette-button");
        boton.style.backgroundColor = definicion.color;
        boton.style.color = TextColorFor(definicion.color);
        contenedor.Add(boton);
        return boton;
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

    // ---------- Grilla ----------

    private void RefreshGrid()
    {
        gridElement.Clear();

        if (target == null)
        {
            cellElements = null;
            var mensaje = new Label("Crea un mapa con 'Nuevo mapa'");
            mensaje.AddToClassList("hint");
            gridElement.Add(mensaje);
            return;
        }

        var tileSet = CurrentTileSet();

        // Con una propuesta pendiente se muestra la alternativa elegida; si no, el mapa real.
        var grid = selectedProposal != null ? selectedProposal.grid : target.Grid;
        cellElements = new VisualElement[grid.Width, grid.Height];

        for (int y = grid.Height - 1; y >= 0; y--)
        {
            var fila = new VisualElement();
            fila.AddToClassList("grid-row");

            for (int x = 0; x < grid.Width; x++)
            {
                var celda = new VisualElement();
                celda.AddToClassList("cell");
                ApplyTileStyle(celda, grid.GetTiles(x, y), tileSet);

                // Los bordes de cada bloque (una sala) se marcan para ver la estructura de salas.
                celda.EnableInClassList("cell--edge-r", x % RoomExpander.BlockWidth == RoomExpander.BlockWidth - 1);
                celda.EnableInClassList("cell--edge-b", y % RoomExpander.BlockHeight == 0);

                celda.userData = new Vector2Int(x, y);
                cellElements[x, y] = celda;
                fila.Add(celda);
            }

            gridElement.Add(fila);
        }

        UpdateOverlays();
    }

    // Vuelve a colorear las celdas con el mapa actual (sin reconstruir elementos).
    private void RestyleCells()
    {
        if (target == null || cellElements == null)
        {
            return;
        }

        var grid = selectedProposal != null ? selectedProposal.grid : target.Grid;

        if (grid.Width != cellElements.GetLength(0) || grid.Height != cellElements.GetLength(1))
        {
            RefreshGrid();
            return;
        }

        var tileSet = CurrentTileSet();

        for (int x = 0; x < grid.Width; x++)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                ApplyTileStyle(cellElements[x, y], grid.GetTiles(x, y), tileSet);
            }
        }

        UpdateOverlays();
    }

    // Marcas encima de los colores de tile: color de region, salas propuestas, seleccion y salas protegidas.
    // Son solo de la herramienta: la construccion en la escena no las usa.
    private void UpdateOverlays()
    {
        if (target == null || cellElements == null)
        {
            return;
        }

        var macro = target.Macro;
        bool hayPropuesta = selectedProposal != null;

        var colores = new Dictionary<int, Color>();
        foreach (var region in target.Regions)
        {
            colores[region.id] = region.color;
        }

        int ancho = cellElements.GetLength(0);
        int alto = cellElements.GetLength(1);

        for (int x = 0; x < ancho; x++)
        {
            for (int y = 0; y < alto; y++)
            {
                int mx = x / RoomExpander.BlockWidth;
                int my = y / RoomExpander.BlockHeight;
                bool enMapa = mx < macro.Width && my < macro.Height;

                bool propuesta = hayPropuesta && enMapa && pendingMask != null && pendingMask[mx, my];
                bool seleccionada = !hayPropuesta && enMapa && IsInSelection(mx, my);
                bool protegida = enMapa && macro.IsBlocked(mx, my);

                var celda = cellElements[x, y];
                celda.EnableInClassList("cell--region", seleccionada);
                celda.EnableInClassList("cell--locked", protegida);

                if (propuesta)
                {
                    SetTint(celda, true, new Color(0.21f, 0.48f, 0.96f, 0.30f));
                }
                else if (enMapa && colores.TryGetValue(macro.GetRegion(mx, my), out Color color))
                {
                    SetTint(celda, true, new Color(color.r, color.g, color.b, 0.42f));
                }
                else
                {
                    SetTint(celda, false, Color.clear);
                }
            }
        }
    }

    // Capa de color traslucida encima del tile (se crea la primera vez que hace falta).
    private static void SetTint(VisualElement celda, bool visible, Color color)
    {
        VisualElement capa = celda.childCount > 0 ? celda[0] : null;

        if (!visible)
        {
            if (capa != null)
            {
                capa.style.display = DisplayStyle.None;
            }

            return;
        }

        if (capa == null)
        {
            capa = new VisualElement();
            capa.pickingMode = PickingMode.Ignore;
            capa.style.position = Position.Absolute;
            capa.style.left = 0;
            capa.style.top = 0;
            capa.style.right = 0;
            capa.style.bottom = 0;
            celda.Add(capa);
        }

        capa.style.display = DisplayStyle.Flex;
        capa.style.backgroundColor = color;
    }

    // ---------- Mapa nuevo / TileSets por defecto ----------

    private void NewMap()
    {
        int w = rootVisualElement.Q<IntegerField>("width-field").value;
        int h = rootVisualElement.Q<IntegerField>("height-field").value;

        if (w < 1 || h < 1 || w > 12 || h > 10)
        {
            SetStatus("Tamaño inválido: entre 1 y 12 salas de ancho y entre 1 y 10 de alto.", true);
            return;
        }

        ClearProposal();
        ClearSelection();
        activeRegionId = 0;

        // Si faltan los TileSets, se usan los del proyecto.
        var tileSetField = rootVisualElement.Q<ObjectField>("tileset-field");
        var salasField = rootVisualElement.Q<ObjectField>("salas-field");

        if (tileSetField.value == null)
        {
            tileSetField.SetValueWithoutNotify(AssetDatabase.LoadAssetAtPath<TileSet>(DefaultTilesPath));
        }

        if (salasField.value == null)
        {
            salasField.SetValueWithoutNotify(AssetDatabase.LoadAssetAtPath<TileSet>(DefaultSalasPath));
        }

        if (target == null)
        {
            var go = new GameObject("Mapa Metroidvania");
            Undo.RegisterCreatedObjectUndo(go, "Crear mapa");
            target = go.AddComponent<MapGridComponent>();
        }

        Undo.RecordObject(target, "Nuevo mapa");
        target.InicializarSalas(w, h);
        target.AsignarTileSet(tileSetField.value as TileSet);
        target.AsignarSalas(salasField.value as TileSet);
        EditorUtility.SetDirty(target);

        RebuildPalette();
        RebuildSketchPalette();
        RebuildRegionList();
        RefreshGrid();
        UpdateSelectionLabel();

        RoomExpander.FineSize(w, h, out int fw, out int fh);
        SetStatus($"Mapa creado: {w} × {h} salas ({fw} × {fh} tiles). Abre la pestaña Asistido y pulsa «Generar» para llenarlo.");
    }

    // ---------- Seleccion de salas ----------

    private bool TryGetBlock(VisualElement celda, out Vector2Int block)
    {
        block = Vector2Int.zero;

        if (target == null || celda == null || !(celda.userData is Vector2Int pos))
        {
            return false;
        }

        var macro = target.Macro;
        block = new Vector2Int(
            Mathf.Min(pos.x / RoomExpander.BlockWidth, macro.Width - 1),
            Mathf.Min(pos.y / RoomExpander.BlockHeight, macro.Height - 1));
        return macro.Width > 0 && macro.Height > 0;
    }

    private bool IsInSelection(int mx, int my)
    {
        return hasSelection
            && mx >= Mathf.Min(selectionStart.x, selectionEnd.x) && mx <= Mathf.Max(selectionStart.x, selectionEnd.x)
            && my >= Mathf.Min(selectionStart.y, selectionEnd.y) && my <= Mathf.Max(selectionStart.y, selectionEnd.y);
    }

    private void BeginSelection(VisualElement celda)
    {
        if (!TryGetBlock(celda, out Vector2Int block))
        {
            return;
        }

        selecting = true;
        hasSelection = true;
        selectionStart = block;
        selectionEnd = block;
        OnSelectionChanged();
    }

    private void ExtendSelection(VisualElement celda)
    {
        if (!TryGetBlock(celda, out Vector2Int block) || block == selectionEnd)
        {
            return;
        }

        selectionEnd = block;
        OnSelectionChanged();
    }

    private void ClearSelection()
    {
        hasSelection = false;
        selecting = false;
        OnSelectionChanged();
    }

    private void OnSelectionChanged()
    {
        UpdateOverlays();
        UpdateSelectionLabel();
    }

    private void UpdateSelectionLabel()
    {
        var etiqueta = rootVisualElement.Q<Label>("selection-label");

        if (etiqueta == null)
        {
            return;
        }

        if (assistTool == AssistTool.Sketch)
        {
            etiqueta.text = "Modo dibujar: cada clic coloca una sala del tipo elegido arriba. Para seleccionar salas y crear regiones, pulsa «Elegir salas».";
        }
        else if (hasSelection)
        {
            int ancho = Mathf.Abs(selectionEnd.x - selectionStart.x) + 1;
            int alto = Mathf.Abs(selectionEnd.y - selectionStart.y) + 1;
            etiqueta.text = $"Selección: {ancho} × {alto} salas.";
        }
        else
        {
            etiqueta.text = "Arrastra sobre la grilla para elegir salas (cada cuadro grande es una sala).";
        }

        UpdateGenerateTargetLabel();
    }

    private void SetAssistTool(AssistTool tool, bool announce = true)
    {
        assistTool = tool;
        selecting = false;
        sketching = false;

        rootVisualElement.Q<Button>("tool-select-button").EnableInClassList("mode-button--active", tool == AssistTool.Select);
        rootVisualElement.Q<Button>("tool-sketch-button").EnableInClassList("mode-button--active", tool == AssistTool.Sketch);
        rootVisualElement.Q<VisualElement>("sketch-palette").EnableInClassList("hidden", tool != AssistTool.Sketch);
        UpdateSketchFrame();
        UpdateSelectionLabel();

        if (announce)
        {
            SetStatus(tool == AssistTool.Sketch
                ? "Modo dibujar salas: cada clic coloca una sala del tipo elegido."
                : "Modo elegir salas: arrastra sobre el mapa para seleccionarlas.");
        }
    }

    // Mientras se dibuja, el mapa lleva un marco de color: asi se nota que el clic coloca salas en vez de seleccionar.
    private void UpdateSketchFrame()
    {
        rootVisualElement.Q<VisualElement>("grid-scroll")
            .EnableInClassList("grid-area--sketch", currentPanel == "assisted-panel" && assistTool == AssistTool.Sketch);
    }

    // ---------- Cambios en la grilla de salas ----------

    // Cambios que son solo datos de las salas (a qué región pertenecen): no modifican ningún tile del mapa.
    private void ApplyRoomData(string nombreUndo, Action<MapGrid> cambio)
    {
        Undo.RecordObject(target, nombreUndo);
        cambio(target.Macro);
        target.SincronizarAntes();
        EditorUtility.SetDirty(target);
    }

    // Lo necesario para convertir salas en tiles: los dos TileSets y los tiles que usan las plantillas.
    private bool TryGetTemplates(out TileSet tiles, out TileSet salas, out RoomExpander.FineTiles plantillas)
    {
        tiles = CurrentTileSet();
        salas = CurrentSalasTileSet();
        plantillas = null;

        if (tiles == null || salas == null)
        {
            SetStatus("Asigna los dos TileSets (Tiles y Salas) en la barra superior.", true);
            return false;
        }

        if (!RoomExpander.FineTiles.TryResolve(tiles, out plantillas, out string error))
        {
            SetStatus(error, true);
            return false;
        }

        return true;
    }

    private void ForEachSelectedBlock(Action<int, int> accion)
    {
        for (int mx = Mathf.Min(selectionStart.x, selectionEnd.x); mx <= Mathf.Max(selectionStart.x, selectionEnd.x); mx++)
        {
            for (int my = Mathf.Min(selectionStart.y, selectionEnd.y); my <= Mathf.Max(selectionStart.y, selectionEnd.y); my++)
            {
                accion(mx, my);
            }
        }
    }

    private bool CanEditMap(bool needsSelection)
    {
        if (target == null)
        {
            SetStatus("Primero crea un mapa con 'Nuevo mapa'.", true);
            return false;
        }

        if (selectedProposal != null)
        {
            SetStatus("Hay una propuesta pendiente: acéptala o recházala antes de hacer otros cambios.", true);
            return false;
        }

        if (needsSelection && !hasSelection)
        {
            SetStatus(assistTool == AssistTool.Sketch
                ? "Estás en modo «Dibujar salas»: cambia a «Elegir salas» y arrastra sobre el mapa para seleccionar."
                : "Primero arrastra sobre el mapa para elegir las salas.", true);
            return false;
        }

        return true;
    }

    // "Dibujar salas": rehace el bloque dibujado; en las salas vecinas solo abre o cierra el hueco de paso hacia él.
    private void SketchBlock(VisualElement celda)
    {
        if (!TryGetBlock(celda, out Vector2Int block) || target == null)
        {
            return;
        }

        var macro = target.Macro;

        if (macro.GetTiles(block.x, block.y) == sketchTile)
        {
            return;
        }

        if (macro.IsBlocked(block.x, block.y))
        {
            SetStatus("Sala protegida: desprotégela para cambiarla.", true);
            return;
        }

        if (!TryGetTemplates(out _, out TileSet salas, out var plantillas))
        {
            return;
        }

        Undo.RecordObject(target, "Dibujar sala");
        macro.SetTiles(block.x, block.y, sketchTile);
        RoomExpander.ApplySketch(target.Grid, macro, block.x, block.y, salas, plantillas, target.MapSeed);
        target.SincronizarAntes();
        EditorUtility.SetDirty(target);
        Undo.CollapseUndoOperations(strokeUndoGroup);
        RestyleCells();
    }

    // ---------- Regiones ----------

    private MapRegion ActiveRegion()
    {
        return target != null && activeRegionId > 0 ? target.FindRegion(activeRegionId) : null;
    }

    private void RebuildRegionList()
    {
        var lista = rootVisualElement.Q<VisualElement>("region-list");
        lista.Clear();

        if (target == null)
        {
            SyncRegionFields();
            return;
        }

        if (ActiveRegion() == null)
        {
            activeRegionId = 0;
        }

        var macro = target.Macro;

        // Primera fila: generar sin region (se llenan las salas vacias de todo el mapa).
        var todo = new Button(() => SelectRegion(0));
        todo.text = "Todo el mapa (salas vacías)";
        todo.AddToClassList("region-row");
        todo.EnableInClassList("region-row--active", activeRegionId == 0);
        todo.style.borderLeftColor = new Color(0.45f, 0.48f, 0.54f);
        lista.Add(todo);

        foreach (var region in target.Regions)
        {
            int cantidad = 0;
            for (int x = 0; x < macro.Width; x++)
            {
                for (int y = 0; y < macro.Height; y++)
                {
                    if (macro.GetRegion(x, y) == region.id)
                    {
                        cantidad++;
                    }
                }
            }

            int id = region.id;
            var fila = new Button(() => SelectRegion(id));
            fila.text = $"{region.id} · {region.nombre} ({cantidad} salas)";
            fila.AddToClassList("region-row");
            fila.EnableInClassList("region-row--active", region.id == activeRegionId);
            fila.style.borderLeftColor = region.color;
            lista.Add(fila);
        }

        SyncRegionFields();
        UpdateGenerateTargetLabel();
    }

    // Los campos de nombre y color muestran los de la región activa (y se apagan si no hay ninguna).
    private void SyncRegionFields()
    {
        var nombre = rootVisualElement.Q<TextField>("region-name-field");
        var color = rootVisualElement.Q<ColorField>("region-color-field");
        var region = ActiveRegion();

        nombre.SetEnabled(region != null);
        color.SetEnabled(region != null);
        nombre.SetValueWithoutNotify(region != null ? region.nombre : "");
        color.SetValueWithoutNotify(region != null ? region.color : Color.gray);
    }

    private void SelectRegion(int id)
    {
        activeRegionId = id;
        RebuildRegionList();
    }

    private void NewRegion()
    {
        // La region nace con las salas que hay seleccionadas.
        if (!CanEditMap(true))
        {
            return;
        }

        Undo.RecordObject(target, "Nueva región");
        var color = RegionPalette[target.Regions.Count % RegionPalette.Length];
        var region = target.CreateRegion("Región " + (target.Regions.Count + 1), color);
        activeRegionId = region.id;
        EditorUtility.SetDirty(target);

        AssignSelection();
    }

    private void AssignSelection()
    {
        if (!CanEditMap(true))
        {
            return;
        }

        var region = ActiveRegion();

        if (region == null)
        {
            SetStatus("No hay una región activa: crea una o elige una de la lista.", true);
            return;
        }

        int asignadas = 0;
        ApplyRoomData("Asignar región", macro =>
        {
            ForEachSelectedBlock((mx, my) =>
            {
                if (macro.GetRegion(mx, my) != region.id)
                {
                    macro.SetRegion(mx, my, region.id);
                    asignadas++;
                }
            });
        });

        RebuildRegionList();
        RestyleCells();
        SetStatus($"{asignadas} salas asignadas a la región «{region.nombre}».");
    }

    private void UnassignSelection()
    {
        if (!CanEditMap(true))
        {
            return;
        }

        int quitadas = 0;
        ApplyRoomData("Quitar de la región", macro =>
        {
            ForEachSelectedBlock((mx, my) =>
            {
                if (macro.GetRegion(mx, my) != 0)
                {
                    macro.SetRegion(mx, my, 0);
                    quitadas++;
                }
            });
        });

        RebuildRegionList();
        RestyleCells();
        SetStatus($"{quitadas} salas quedaron sin región.");
    }

    private void DeleteRegion()
    {
        if (!CanEditMap(false))
        {
            return;
        }

        var region = ActiveRegion();

        if (region == null)
        {
            SetStatus("No hay una región activa para eliminar.", true);
            return;
        }

        string nombre = region.nombre;
        int id = region.id;
        ApplyRoomData("Eliminar región", macro => target.RemoveRegion(id));
        activeRegionId = 0;

        RebuildRegionList();
        RestyleCells();
        SetStatus($"Región «{nombre}» eliminada. Sus salas se conservan, sin región.");
    }

    private void OnRegionNameChanged(string valor)
    {
        var region = ActiveRegion();

        if (region == null || region.nombre == valor)
        {
            return;
        }

        Undo.RecordObject(target, "Renombrar región");
        region.nombre = valor;
        EditorUtility.SetDirty(target);
        RebuildRegionList();
    }

    private void OnRegionColorChanged(Color valor)
    {
        var region = ActiveRegion();

        if (region == null || region.color == valor)
        {
            return;
        }

        Undo.RecordObject(target, "Cambiar color de región");
        region.color = valor;
        EditorUtility.SetDirty(target);
        RebuildRegionList();
        UpdateOverlays();
    }

    // Protege (o desprotege) las salas seleccionadas que ya tienen un tipo: ni el asistente ni el pincel las tocan.
    private void SetSelectionLock(bool proteger)
    {
        if (!CanEditMap(true))
        {
            return;
        }

        var macro = target.Macro;
        int cambiadas = 0;
        int vacias = 0;

        Undo.RecordObject(target, proteger ? "Proteger salas" : "Desproteger salas");

        ForEachSelectedBlock((mx, my) =>
        {
            if (proteger && macro.GetTiles(mx, my) == MapGrid.Vacio)
            {
                vacias++;
                return;
            }

            if (macro.IsBlocked(mx, my) != proteger)
            {
                macro.Blocked(mx, my, proteger);
                cambiadas++;
            }
        });

        target.SincronizarAntes();
        EditorUtility.SetDirty(target);
        UpdateOverlays();

        string omitidas = vacias > 0 ? $" ({vacias} vacías no se pueden proteger)" : "";
        SetStatus(proteger ? $"{cambiadas} salas protegidas{omitidas}." : $"{cambiadas} salas desprotegidas.");
    }

    // ---------- Asistente ----------

    private void UpdateGenerateTargetLabel()
    {
        var etiqueta = rootVisualElement.Q<Label>("generate-target-label");

        if (etiqueta == null)
        {
            return;
        }

        if (target == null)
        {
            etiqueta.text = "";
            return;
        }

        var region = ActiveRegion();
        GenerationMask.BuildMacro(target.Macro, region != null ? region.id : 0, out _, out _, out int cantidad);

        etiqueta.text = region != null
            ? $"Se rehará la región «{region.nombre}»: {cantidad} salas (las protegidas no cambian)."
            : $"Se llenarán las salas vacías de todo el mapa ({cantidad}).";

        UpdateGuide();
    }

    // Mensaje de "siguiente paso" arriba del panel Asistido: cambia segun lo que ya hizo el usuario.
    private void UpdateGuide()
    {
        var guia = rootVisualElement.Q<Label>("guide-label");

        if (guia == null)
        {
            return;
        }

        if (target == null)
        {
            guia.text = "Primero crea un mapa con «Nuevo mapa» (barra de arriba).";
            return;
        }

        if (selectedProposal != null)
        {
            guia.text = "Hay una propuesta lista. Elige una alternativa para verla en el mapa y pulsa «Aceptar» (o «Rechazar»).";
            return;
        }

        if (assistTool == AssistTool.Sketch)
        {
            guia.text = "Estás dibujando salas: cada clic en el mapa coloca una sala. Para elegir un área y crear una región, pulsa «Elegir salas».";
            return;
        }

        var region = ActiveRegion();
        GenerationMask.BuildMacro(target.Macro, region != null ? region.id : 0, out _, out _, out int cantidad);

        if (region != null)
        {
            guia.text = cantidad > 0
                ? $"Pulsa «Generar» para que el asistente cree las salas de la región «{region.nombre}»."
                : $"La región «{region.nombre}» no tiene salas. Arrastra sobre el mapa para elegir salas y pulsa «Nueva región con la selección».";
        }
        else if (hasSelection)
        {
            guia.text = "Pulsa «Nueva región con la selección» para agrupar esas salas, o «Generar» para llenar todo el mapa.";
        }
        else if (cantidad == 0)
        {
            guia.text = "El mapa ya está lleno. Elige salas para rehacerlas, o pulsa «Construir» para verlo en la escena.";
        }
        else
        {
            guia.text = "Atajo: pulsa «Generar» para llenar todo el mapa. O arrastra sobre el mapa para elegir un área y crear una región.";
        }
    }

    // El asistente genera el esqueleto de salas de la región activa (o de las salas vacías) y propone varias alternativas.
    private void GenerateProposals()
    {
        if (target == null)
        {
            SetStatus("Primero crea un mapa con 'Nuevo mapa'.", true);
            return;
        }

        var tileSet = CurrentTileSet();
        if (tileSet == null)
        {
            SetStatus("Asigna un TileSet de tiles (campo Tiles) en la barra superior.", true);
            return;
        }

        var salas = CurrentSalasTileSet();
        if (salas == null)
        {
            SetStatus("Asigna un TileSet de salas (campo Salas) en la barra superior.", true);
            return;
        }

        if (!salas.HasSample)
        {
            SetStatus("El TileSet de salas no tiene una matriz de entrenamiento aprendida.", true);
            return;
        }

        var region = ActiveRegion();
        GenerationMask.BuildMacro(target.Macro, region != null ? region.id : 0, out var resolver, out var aplicar, out int aGenerar);

        if (aGenerar == 0)
        {
            SetStatus(region != null
                ? $"La región «{region.nombre}» no tiene salas que generar: asígnale salas o desprotégelas."
                : "No hay salas vacías que generar. Elige una región para rehacerla.", true);
            return;
        }

        int semilla = rootVisualElement.Q<IntegerField>("seed-field").value;
        if (semilla == 0)
        {
            semilla = Environment.TickCount;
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

        var campoCantidad = rootVisualElement.Q<IntegerField>("alternatives-field");
        int cantidad = Mathf.Clamp(campoCantidad.value, 1, ProposalService.MaxAlternatives);
        campoCantidad.SetValueWithoutNotify(cantidad);

        var peticion = new ProposalService.LayoutRequest
        {
            fine = target.Grid,
            macro = target.Macro,
            fineTiles = tileSet,
            macroTiles = salas,
            solveMask = resolver,
            applyMask = aplicar,
            mapSeed = target.MapSeed
        };

        var conjunto = ProposalService.GenerateLayouts(peticion, generador, cantidad, semilla, ReadWeights());

        if (!conjunto.Any)
        {
            SetStatus(conjunto.failureMessage, true);
            return;
        }

        pending = conjunto;
        pendingMask = aplicar;
        selectedProposal = conjunto.Recommended;
        ShowProposal();

        string fallos = conjunto.failures > 0 ? $" ({conjunto.failures} no se pudieron generar)" : "";
        string recomendada = conjunto.alternatives.Count > 1
            ? $" Recomendada: alternativa 1 ({conjunto.Recommended.score.total:0.0} puntos)."
            : "";
        SetStatus($"{algoritmo}: {conjunto.alternatives.Count} alternativas para {aGenerar} salas{fallos}.{recomendada} Elige una y presiona Aceptar, o Rechazar.");
    }

    private HeuristicWeights ReadWeights()
    {
        return new HeuristicWeights
        {
            connectivity = rootVisualElement.Q<Slider>("weight-connectivity").value,
            coverage = rootVisualElement.Q<Slider>("weight-coverage").value,
            cleanliness = rootVisualElement.Q<Slider>("weight-cleanliness").value
        };
    }

    // Al mover un peso se vuelven a puntuar y ordenar las alternativas ya generadas, sin generar de nuevo.
    private void OnWeightsChanged()
    {
        if (pending == null)
        {
            return;
        }

        ProposalService.Rerank(pending, ReadWeights());
        RebuildAlternativesList();
        UpdateProposalDetail();
    }

    private void ShowProposal()
    {
        rootVisualElement.Q<VisualElement>("proposal-actions").RemoveFromClassList("hidden");
        RebuildAlternativesList();
        UpdateProposalDetail();
        RefreshGrid();
        UpdateGuide();
    }

    // Un boton por alternativa, en orden de puntaje; la primera lleva la estrella de "recomendada".
    private void RebuildAlternativesList()
    {
        var lista = rootVisualElement.Q<VisualElement>("alternatives-list");
        lista.Clear();

        bool hayVarias = pending.alternatives.Count > 1;

        for (int i = 0; i < pending.alternatives.Count; i++)
        {
            var alternativa = pending.alternatives[i];

            var boton = new Button(() => SelectAlternative(alternativa));
            boton.AddToClassList("alternative-button");
            boton.EnableInClassList("alternative-button--selected", alternativa == selectedProposal);

            string estrella = hayVarias && i == 0 ? "★ " : "";
            string puntaje = hayVarias ? $"  ·  {alternativa.score.total:0.0}" : "";
            boton.text = $"{estrella}Alternativa {i + 1}{puntaje}";

            lista.Add(boton);
        }
    }

    // Compara las heurísticas del mapa actual ("Antes") con las de la alternativa elegida ("Después").
    private void UpdateProposalDetail()
    {
        var tabla = rootVisualElement.Q<VisualElement>("comparison-table");
        var detalle = rootVisualElement.Q<Label>("alternative-detail");
        tabla.Clear();

        var tiles = CurrentTileSet();

        if (selectedProposal == null || target == null || tiles == null)
        {
            detalle.text = "";
            return;
        }

        var antes = MapEvaluator.Evaluate(target.Grid, tiles);
        var despues = selectedProposal.score;

        AddComparisonRow(tabla, "", "Antes", "Después", "Cambio", "comparison-row--header");
        AddMetricRow(tabla, "Conectividad", antes.connectivity, despues.connectivity);
        AddMetricRow(tabla, "Cobertura", antes.coverage, despues.coverage);
        AddMetricRow(tabla, "Limpieza", antes.cleanliness, despues.cleanliness);

        detalle.text = $"Antes: tu mapa actual. Después: la alternativa elegida. Semilla {selectedProposal.seed}.";

        if (pending.alternatives.Count > 1)
        {
            detalle.text += " El puntaje de la lista compara solo las alternativas entre sí.";
        }
    }

    private static void AddMetricRow(VisualElement tabla, string nombre, float antes, float despues)
    {
        float cambio = despues - antes;
        bool igual = Mathf.Abs(cambio) < 0.0005f;
        string texto = igual ? "=" : (cambio > 0 ? "+" : "") + cambio.ToString("0.000");
        string clase = igual ? null : cambio > 0 ? "comparison-row--better" : "comparison-row--worse";

        AddComparisonRow(tabla, nombre, antes.ToString("0.000"), despues.ToString("0.000"), texto, clase);
    }

    private static void AddComparisonRow(VisualElement tabla, string nombre, string antes, string despues, string cambio, string clase)
    {
        var fila = new VisualElement();
        fila.AddToClassList("comparison-row");

        if (clase != null)
        {
            fila.AddToClassList(clase);
        }

        foreach (var (texto, columna) in new[] { (nombre, "comparison-name"), (antes, "comparison-value"), (despues, "comparison-value"), (cambio, "comparison-change") })
        {
            var celda = new Label(texto);
            celda.AddToClassList(columna);
            fila.Add(celda);
        }

        tabla.Add(fila);
    }

    private void SelectAlternative(Proposal alternativa)
    {
        selectedProposal = alternativa;
        RebuildAlternativesList();
        UpdateProposalDetail();
        RefreshGrid();
    }

    // Aplica la alternativa elegida: reescribe SOLO las salas que la propuesta podía cambiar; el resto del mapa no se toca.
    private void AcceptProposal()
    {
        if (pending == null || selectedProposal == null || target == null)
        {
            return;
        }

        if (!TryGetTemplates(out TileSet tiles, out TileSet salas, out var plantillas))
        {
            return;
        }

        var origen = selectedProposal.macro;
        var mascara = pendingMask;
        var antes = MapEvaluator.Evaluate(target.Grid, tiles);
        int aplicadas = 0;

        ClearProposal();

        Undo.RecordObject(target, "Aceptar propuesta");
        var macro = target.Macro;
        var salasPrevias = macro.Clone();

        for (int x = 0; x < macro.Width; x++)
        {
            for (int y = 0; y < macro.Height; y++)
            {
                if (mascara[x, y])
                {
                    macro.SetTiles(x, y, origen.GetTiles(x, y));
                    aplicadas++;
                }
            }
        }

        RoomExpander.RewriteBlocks(target.Grid, salasPrevias, macro, mascara, salas, plantillas, target.MapSeed);
        target.SincronizarAntes();
        EditorUtility.SetDirty(target);

        var despues = MapEvaluator.Evaluate(target.Grid, tiles);
        RebuildRegionList();
        RefreshGrid();
        SetStatus($"Propuesta aceptada ({aplicadas} salas). Conectividad {antes.connectivity:0.00} → {despues.connectivity:0.00}, " +
                  $"cobertura {antes.coverage:0.00} → {despues.coverage:0.00}, limpieza {antes.cleanliness:0.00} → {despues.cleanliness:0.00}. Ctrl+Z lo deshace.");
    }

    private void RejectProposal()
    {
        if (pending == null)
        {
            return;
        }

        ClearProposal();
        RefreshGrid();
        SetStatus("Propuesta rechazada: el mapa no cambió.");
    }

    // Olvida la propuesta pendiente y oculta sus botones (no redibuja la grilla: lo hace quien llama).
    private void ClearProposal()
    {
        pending = null;
        pendingMask = null;
        selectedProposal = null;

        rootVisualElement.Q<VisualElement>("proposal-actions")?.AddToClassList("hidden");
        UpdateGuide();
    }

    // ---------- Escena ----------

    // "Construir": crea en la escena el mapa 2D (Tilemaps con colisiones). Las regiones NO se construyen.
    private void BuildMap()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            SetStatus("Sal del modo Play antes de construir el mapa.", true);
            return;
        }

        if (target == null)
        {
            SetStatus("Primero crea un mapa con 'Nuevo mapa'.", true);
            return;
        }

        var tileSet = CurrentTileSet();

        if (tileSet == null)
        {
            SetStatus("Asigna un TileSet de tiles antes de construir.", true);
            return;
        }

        if (selectedProposal != null)
        {
            SetStatus("Hay una propuesta pendiente: acéptala o recházala antes de construir.", true);
            return;
        }

        var informe = MapBuilder.Build(target, tileSet);
        if (informe.error != null)
        {
            SetStatus(informe.error, true);
            return;
        }

        string estadoJugador = informe.playerPlaced
            ? "Pulsa Play para controlar al jugador."
            : "No se encontró un lugar con piso y espacio para el jugador.";
        SetStatus($"Se construyeron {informe.Total} celdas en 2D ({informe.solid} sólidas, {informe.platforms} plataformas, {informe.doors} puertas, {informe.background} de fondo, {informe.prefabs} con prefab, {informe.skipped} vacías sin construir). {estadoJugador}", !informe.playerPlaced);
    }

    // "Ver en escena": enfoca la vista de escena en el mapa ya construido.
    private void ViewInScene()
    {
        if (target == null)
        {
            SetStatus("Primero crea un mapa con 'Nuevo mapa'.", true);
            return;
        }

        var raiz = MapBuilder.FindBuilt(target);

        if (raiz == null)
        {
            SetStatus("Primero construye el mapa con 'Construir'.", true);
            return;
        }

        MapBuilder.ShowInSceneView(target, raiz);
        SetStatus("Mapa mostrado en la vista de escena.");
    }

    // ---------- Matrices de entrenamiento ----------

    // "Exportar": guarda el esqueleto de salas del mapa en el formato de entrenamiento, para usarlo con "Cargar matriz".
    private void ExportMatrix()
    {
        if (target == null)
        {
            SetStatus("Primero crea un mapa con 'Nuevo mapa'.", true);
            return;
        }

        var salas = CurrentSalasTileSet();

        if (salas == null)
        {
            SetStatus("Asigna un TileSet de salas antes de exportar.", true);
            return;
        }

        if (selectedProposal != null)
        {
            SetStatus("Hay una propuesta pendiente: acéptala o recházala antes de exportar el mapa.", true);
            return;
        }

        // Las salas vacías se exportan como macizo (id M), que es "no hay nada".
        int macizo = 0;
        for (int i = 0; i < salas.Tiles.Count; i++)
        {
            if (salas.Tiles[i].id == "M")
            {
                macizo = i;
                break;
            }
        }

        if (!TrainingMatrix.TryExport(target.Macro, salas, out string texto, out string error, macizo))
        {
            SetStatus(error, true);
            return;
        }

        string carpeta = Path.Combine(Application.dataPath, "TrainingData");
        Directory.CreateDirectory(carpeta);

        string ruta = EditorUtility.SaveFilePanel("Exportar salas como matriz", carpeta, "salas_exportadas", "txt");
        if (string.IsNullOrEmpty(ruta))
        {
            return;
        }

        File.WriteAllText(ruta, texto);
        AssetDatabase.Refresh();
        SetStatus("Matriz exportada: " + Path.GetFileName(ruta) + ". Cárgala con 'Cargar matriz de salas...' para que el asistente aprenda de ella.");
    }

    // "Cargar matriz de salas": elige un .txt/.csv, comprueba que sea valido y lo asigna como matriz de entrenamiento de las salas.
    private void LoadTrainingMatrix()
    {
        var salas = CurrentSalasTileSet();

        if (salas == null)
        {
            SetStatus("Asigna un TileSet de salas en la barra superior antes de cargar una matriz.", true);
            return;
        }

        string origen = EditorUtility.OpenFilePanel("Matriz de entrenamiento de salas", "", "txt,csv");
        if (string.IsNullOrEmpty(origen))
        {
            return;
        }

        try
        {
            salas.Learn(File.ReadAllText(origen));
        }
        catch (FormatException ex)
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

        var serializado = new SerializedObject(salas);
        serializado.FindProperty("matrizEntrenamiento").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(destino);
        serializado.ApplyModifiedProperties();
        EditorUtility.SetDirty(salas);

        SetStatus("Matriz de salas cargada: " + salas.Width + " x " + salas.Height + ".");
    }

    // "Tiles y salas": muestra el Inspector de un TileSet dentro de la ventana para editar nombre, color, sprite, prefab y fisica de sus tiles.
    private void ShowTilesPanel()
    {
        var eleccion = rootVisualElement.Q<DropdownField>("tileset-choice");

        if (eleccion.choices == null || eleccion.choices.Count == 0)
        {
            eleccion.choices = new List<string> { "Tiles", "Salas" };
            eleccion.index = 0;
            eleccion.RegisterValueChangedCallback(_ => RebuildTilesInspector());
        }

        RebuildTilesInspector();
        ShowPanel("tiles-panel");
    }

    private void RebuildTilesInspector()
    {
        var contenedor = rootVisualElement.Q<VisualElement>("tiles-inspector");
        contenedor.Clear();

        bool editaSalas = rootVisualElement.Q<DropdownField>("tileset-choice").value == "Salas";
        var tileSet = editaSalas ? CurrentSalasTileSet() : CurrentTileSet();

        if (tileSet == null)
        {
            var aviso = new Label("Asigna ese TileSet en la barra superior para editarlo.");
            aviso.AddToClassList("hint");
            contenedor.Add(aviso);
            return;
        }

        contenedor.Add(new InspectorElement(tileSet));
        contenedor.TrackSerializedObjectValue(new SerializedObject(tileSet), _ =>
        {
            RebuildPalette();
            RebuildSketchPalette();
            RefreshGrid();
        });
    }

    // ---------- Estado, paneles y guardado ----------

    private void SetStatus(string texto, bool esError = false)
    {
        var status = rootVisualElement.Q<Label>("status-label");
        status.text = texto;
        status.EnableInClassList("status-label--error", esError);
    }

    // Muestra uno de los paneles del recuadro inferior (pincel, asistente o tiles) y marca la pestaña activa.
    private void ShowPanel(string panelName)
    {
        currentPanel = panelName;
        selecting = false;
        sketching = false;
        painting = false;

        foreach (var nombre in PanelNames)
        {
            rootVisualElement.Q<VisualElement>(nombre).EnableInClassList("hidden", nombre != panelName);
        }

        rootVisualElement.Q<Button>("mode-normal").EnableInClassList("mode-button--active", panelName == "normal-panel");
        rootVisualElement.Q<Button>("mode-assisted").EnableInClassList("mode-button--active", panelName == "assisted-panel");

        // Los limites entre salas (lineas tenues) solo se muestran al elegir salas en la pestaña Asistido.
        gridElement?.EnableInClassList("grid--blocks", panelName == "assisted-panel");

        // Al entrar en Asistido siempre se empieza eligiendo salas (nunca dibujando por accidente).
        if (panelName == "assisted-panel")
        {
            SetAssistTool(AssistTool.Select, false);
            RebuildRegionList();
            UpdateSelectionLabel();
        }

        UpdateSketchFrame();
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

    private void SelectSketch(int tipo)
    {
        sketchTile = tipo;

        for (int i = 0; i < sketchButtons.Count; i++)
        {
            sketchButtons[i].EnableInClassList("palette-button--selected", i == tipo);
        }

        rootVisualElement.Q<Button>("sketch-erase")
            .EnableInClassList("palette-button--selected", tipo == MapGrid.Vacio);
    }

    // ---------- Puntero ----------

    private void OnGridPointerDown(PointerDownEvent evt)
    {
        if (evt.button != 0)
        {
            return;
        }

        if (selectedProposal != null)
        {
            SetStatus("Hay una propuesta pendiente: acéptala o recházala (pestaña Asistido) antes de pintar o elegir salas.", true);
            return;
        }

        var celda = evt.target as VisualElement;

        if (currentPanel == "assisted-panel")
        {
            if (assistTool == AssistTool.Sketch)
            {
                Undo.IncrementCurrentGroup();
                strokeUndoGroup = Undo.GetCurrentGroup();
                sketching = true;
                SketchBlock(celda);
            }
            else
            {
                BeginSelection(celda);
            }

            return;
        }

        painting = true;
        Undo.IncrementCurrentGroup();
        strokeUndoGroup = Undo.GetCurrentGroup();
        PaintCell(celda);
    }

    private void OnGridPointerMove(PointerMoveEvent evt)
    {
        var celda = evt.target as VisualElement;
        ShowCellPosition(celda);

        if ((evt.pressedButtons & 1) == 0)
        {
            painting = false;
            selecting = false;
            sketching = false;
            return;
        }

        if (selecting)
        {
            ExtendSelection(celda);
        }
        else if (sketching)
        {
            SketchBlock(celda);
        }
        else if (painting)
        {
            PaintCell(celda);
        }
    }

    private void ShowCellPosition(VisualElement celda)
    {
        if (celda != null && celda.userData is Vector2Int pos)
        {
            rootVisualElement.Q<Label>("cell-label").text =
                $"Celda: ({pos.x}, {pos.y}) · sala ({pos.x / RoomExpander.BlockWidth}, {pos.y / RoomExpander.BlockHeight})";
        }
    }

    // Pincel de tiles: retoca una celda. No se puede pintar dentro de una sala protegida.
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

        int mx = pos.x / RoomExpander.BlockWidth;
        int my = pos.y / RoomExpander.BlockHeight;
        var macro = target.Macro;

        if (mx < macro.Width && my < macro.Height && macro.IsBlocked(mx, my))
        {
            SetStatus("Sala protegida: desprotégela (pestaña Asistido) para modificarla.", true);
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
        // Si el mapa cambia por Ctrl+Z / Ctrl+Y, una propuesta pendiente ya no corresponde a este mapa.
        ClearProposal();

        if (target != null)
        {
            target.Recargar();
        }

        if (gridElement != null)
        {
            RebuildRegionList();
            RefreshGrid();
        }
    }
}

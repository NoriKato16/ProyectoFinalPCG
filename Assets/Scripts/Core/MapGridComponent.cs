using System;
using System.Collections.Generic;
using Laboratorios.Lab10.WaveFunctionCollapse;
using UnityEngine;

// Una region del mapa: un grupo de salas con un id y un color. El color se ve solo en la herramienta, nunca en la escena.
[Serializable]
public class MapRegion
{
    public int id;
    public string nombre;
    public Color color = Color.white;
}

/*
 * El mapa de la escena tiene DOS grillas:
 *   - Grilla de SALAS (Macro): un tipo de sala por celda. Aqui viven las regiones y las protecciones.
 *   - Grilla de TILES (Grid): lo que se pinta, se evalua y se construye. Cada sala ocupa un bloque de
 *     RoomExpander.BlockWidth x RoomExpander.BlockHeight tiles.
 *
 * Unity no serializa arrays multidimensionales, asi que todo se guarda en arrays planos (x + y * ancho) y
 * se reconstruye al cargar.
 */
public class MapGridComponent : MonoBehaviour
{
    [SerializeField] private TileSet tileSetActivo;
    [SerializeField] private TileSet salasTileSet;

    // Tamaño de la grilla de tiles.
    [SerializeField] private int width;
    [SerializeField] private int height;
    [SerializeField] private int[] tilesGuardados;
    [SerializeField] private bool[] lockedGuardados;

    // Grilla de salas.
    [SerializeField] private int macroWidth;
    [SerializeField] private int macroHeight;
    [SerializeField] private int[] macroGuardado;
    [SerializeField] private bool[] macroLockedGuardado;
    [SerializeField] private int[] regionGuardada;

    [SerializeField] private List<MapRegion> regiones = new List<MapRegion>();
    [SerializeField] private int siguienteRegion = 1;

    // Semilla propia del mapa: decide las variantes de cada sala (plataformas, charcos...) de forma estable.
    [SerializeField] private int semillaMapa = 1;

    public TileSet TileSetActivo => tileSetActivo;
    public TileSet SalasTileSet => salasTileSet;
    public int MacroWidth => macroWidth;
    public int MacroHeight => macroHeight;
    public int MapSeed => semillaMapa;
    public IReadOnlyList<MapRegion> Regions => regiones;

    private MapGrid mapGrid;
    private MapGrid macroGrid;

    public MapGrid Grid
    {
        get
        {
            if (mapGrid == null)
            {
                LoadSaveGrid();
            }

            return mapGrid;
        }
    }

    public MapGrid Macro
    {
        get
        {
            if (macroGrid == null)
            {
                LoadSaveGrid();
            }

            return macroGrid;
        }
    }

    private void LoadSaveGrid()
    {
        mapGrid = new MapGrid(width, height);
        int limite = width * height;

        // Solo se cargan si coinciden con el tamano actual; si cambiaron width/height el respaldo quedo obsoleto.
        if (tilesGuardados != null && tilesGuardados.Length == limite &&
            lockedGuardados != null && lockedGuardados.Length == limite)
        {
            for (int i = 0; i < tilesGuardados.Length; i++)
            {
                int x = i % width;
                int y = i / width;

                mapGrid.SetTiles(x, y, tilesGuardados[i]);
                mapGrid.Blocked(x, y, lockedGuardados[i]);
            }
        }

        macroGrid = new MapGrid(macroWidth, macroHeight);
        int macroLimite = macroWidth * macroHeight;

        if (macroGuardado != null && macroGuardado.Length == macroLimite &&
            macroLockedGuardado != null && macroLockedGuardado.Length == macroLimite &&
            regionGuardada != null && regionGuardada.Length == macroLimite)
        {
            for (int i = 0; i < macroLimite; i++)
            {
                int x = i % macroWidth;
                int y = i / macroWidth;

                macroGrid.SetTiles(x, y, macroGuardado[i]);
                macroGrid.Blocked(x, y, macroLockedGuardado[i]);
                macroGrid.SetRegion(x, y, regionGuardada[i]);
            }
        }
    }

    public void AsignarTileSet(TileSet nuevo)
    {
        tileSetActivo = nuevo;
    }

    public void AsignarSalas(TileSet nuevo)
    {
        salasTileSet = nuevo;
    }

    // Descarta el mapa en memoria y lo reconstruye desde el respaldo serializado (lo usa Ctrl+Z).
    public void Recargar()
    {
        LoadSaveGrid();
    }

    // Crea un mapa vacio de macroAncho x macroAlto salas (y su grilla de tiles correspondiente).
    public void InicializarSalas(int newMacroWidth, int newMacroHeight)
    {
        macroWidth = newMacroWidth;
        macroHeight = newMacroHeight;
        RoomExpander.FineSize(newMacroWidth, newMacroHeight, out width, out height);

        mapGrid = new MapGrid(width, height);
        macroGrid = new MapGrid(macroWidth, macroHeight);

        regiones.Clear();
        siguienteRegion = 1;
        semillaMapa = Mathf.Max(1, Environment.TickCount & int.MaxValue);

        SincronizarAntes();
    }

    public void SincronizarAntes()
    {
        int limite = width * height;
        if (tilesGuardados == null || tilesGuardados.Length != limite)
        {
            tilesGuardados = new int[limite];
        }
        if (lockedGuardados == null || lockedGuardados.Length != limite)
        {
            lockedGuardados = new bool[limite];
        }

        for (int i = 0; i < limite; i++)
        {
            int x = i % width;
            int y = i / width;

            tilesGuardados[i] = Grid.GetTiles(x, y);
            lockedGuardados[i] = Grid.IsBlocked(x, y);
        }

        int macroLimite = macroWidth * macroHeight;
        if (macroGuardado == null || macroGuardado.Length != macroLimite)
        {
            macroGuardado = new int[macroLimite];
        }
        if (macroLockedGuardado == null || macroLockedGuardado.Length != macroLimite)
        {
            macroLockedGuardado = new bool[macroLimite];
        }
        if (regionGuardada == null || regionGuardada.Length != macroLimite)
        {
            regionGuardada = new int[macroLimite];
        }

        for (int i = 0; i < macroLimite; i++)
        {
            int x = i % macroWidth;
            int y = i / macroWidth;

            macroGuardado[i] = Macro.GetTiles(x, y);
            macroLockedGuardado[i] = Macro.IsBlocked(x, y);
            regionGuardada[i] = Macro.GetRegion(x, y);
        }
    }

    // ---------- Regiones ----------

    public MapRegion FindRegion(int id)
    {
        for (int i = 0; i < regiones.Count; i++)
        {
            if (regiones[i].id == id)
            {
                return regiones[i];
            }
        }

        return null;
    }

    public MapRegion CreateRegion(string nombre, Color color)
    {
        var region = new MapRegion { id = siguienteRegion++, nombre = nombre, color = color };
        regiones.Add(region);
        return region;
    }

    // Borra la region y deja sus salas sin region (las salas en si no cambian).
    public void RemoveRegion(int id)
    {
        var region = FindRegion(id);
        if (region == null)
        {
            return;
        }

        regiones.Remove(region);

        for (int x = 0; x < Macro.Width; x++)
        {
            for (int y = 0; y < Macro.Height; y++)
            {
                if (Macro.GetRegion(x, y) == id)
                {
                    Macro.SetRegion(x, y, 0);
                }
            }
        }
    }
}

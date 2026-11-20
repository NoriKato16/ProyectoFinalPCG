using Laboratorios.Lab10.WaveFunctionCollapse;
using UnityEngine;

public class MapGridComponent : MonoBehaviour
{
    [SerializeField] private TileSet tileSetActivo;
    [SerializeField] private int width;
    [SerializeField] private int height;
    [SerializeField] private int[] tilesGuardados;
    [SerializeField] private bool[] lockedGuardados;
    public TileSet TileSetActivo => tileSetActivo;
    private MapGrid mapGrid;

    public MapGrid Grid
    {
        get 
        {
           if(mapGrid == null)
            {
                LoadSaveGrid();
            }

           return mapGrid;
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
    }
    public void AsignarTileSet(TileSet nuevo)
    {
        tileSetActivo = nuevo;
    }

    // Descarta el mapa en memoria y lo reconstruye desde el respaldo serializado (lo usa Ctrl+Z).
    public void Recargar()
    {
        LoadSaveGrid();
    }

    public void Inicializar(int newWidth, int newHeight)
    {
        width = newWidth;
        height = newHeight;
        mapGrid = new MapGrid(newWidth, newHeight);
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
            lockedGuardados[i] = Grid.IsBlocked(x,y);
        }
    }
}

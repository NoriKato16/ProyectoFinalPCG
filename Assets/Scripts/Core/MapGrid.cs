using UnityEngine;

public class MapGrid
{
    public int Width;
    public int Height;
    public const int Vacio = -1;
    private int[] tiles;
    private bool[] locked;

    // Region a la que pertenece cada celda (0 = ninguna). Solo se usa en la grilla de salas.
    private int[] regions;

    public MapGrid(int width, int height)
    {
        Width = width;
        Height = height;
        tiles = new int[width * height];
        locked = new bool[width * height];
        regions = new int[width * height];

        for(int i = 0; i < tiles.Length;i++)
        {
            tiles[i] = Vacio;
        }
    }

    private int Indice(int x, int y)
    {
        return x + y * Width;
    }

    public int GetTiles(int x, int y)
    {
        return tiles[Indice(x, y)];
    }

    public void SetTiles(int x, int y, int valor)
    {
        int posicion = Indice(x, y);
        tiles[posicion] = valor;

    }

    public bool IsBlocked(int x, int y)
    {
        return locked[Indice(x,y)];
    }

    public void Blocked(int x, int y, bool valor)
    {
        int posicion = Indice(x, y);
        locked[posicion] = valor;
    }

    public int GetRegion(int x, int y)
    {
        return regions[Indice(x, y)];
    }

    public void SetRegion(int x, int y, int id)
    {
        regions[Indice(x, y)] = id;
    }

    public MapGrid Clone()
    {
        var copia = new MapGrid(Width, Height);
        int limite = Width * Height;
        for (int i = 0; i < limite; i++)
        {
            copia.tiles[i] = tiles[i];
            copia.locked[i] = locked[i];
            copia.regions[i] = regions[i];
        }
        return copia;
    }


}

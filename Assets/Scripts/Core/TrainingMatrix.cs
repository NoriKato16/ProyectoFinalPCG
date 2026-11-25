using System.Text;
using Laboratorios.Lab10.WaveFunctionCollapse;

/*
 * Convierte un mapa del diseñador al MISMO formato de texto que lee TileSet.Learn:
 * una fila por linea, los ids de los tiles separados por coma, y la fila de ARRIBA primero
 * (Learn invierte el eje Y al leer, asi que exportar y volver a cargar deja el mapa igual).
 *
 * Sirve para cerrar el ciclo de iniciativa mixta: el diseñador dibuja o corrige un mapa a mano,
 * lo exporta y lo usa como matriz de entrenamiento para que el asistente aprenda de el.
 */
public static class TrainingMatrix
{
    // emptyTile: si es >= 0, las celdas vacias se escriben con ese tile (por ejemplo "macizo" en una grilla de salas).
    // Si es -1, una celda vacia es un error: no se puede escribir un id para ella.
    public static bool TryExport(MapGrid grid, TileSet tileSet, out string text, out string error, int emptyTile = MapGrid.Vacio)
    {
        text = null;
        error = null;

        if (grid == null || tileSet == null)
        {
            error = "No hay mapa o TileSet para exportar.";
            return false;
        }

        int vacias = 0;
        for (int x = 0; x < grid.Width; x++)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                if (grid.GetTiles(x, y) == MapGrid.Vacio)
                {
                    vacias++;
                }
            }
        }

        if (vacias > 0 && emptyTile < 0)
        {
            error = $"El mapa tiene {vacias} celdas vacías. Píntalas o genéralas antes de exportar.";
            return false;
        }

        var sb = new StringBuilder();

        for (int y = grid.Height - 1; y >= 0; y--)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int tile = grid.GetTiles(x, y);

                if (tile == MapGrid.Vacio)
                {
                    tile = emptyTile;
                }

                if (tile < 0 || tile >= tileSet.Tiles.Count)
                {
                    error = $"La celda ({x}, {y}) usa un tile que no existe en el TileSet ({tile}).";
                    return false;
                }

                if (x > 0)
                {
                    sb.Append(',');
                }

                sb.Append(tileSet.Tiles[tile].id);
            }

            sb.Append('\n');
        }

        text = sb.ToString();
        return true;
    }
}

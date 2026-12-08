using System.Collections.Generic;
using Laboratorios.Lab10.WaveFunctionCollapse;
using UnityEngine;

/*
 * ========================================================
 * HEURISTICAS DE EVALUACION DE MAPAS
 * ========================================================
 *
 * Cada heuristica recibe el MapGrid COMPLETO (no solo la region que se
 * genero) y devuelve un numero entre 0 y 1, donde 1 es lo mejor.
 * Sirven para COMPARAR alternativas entre si, no como nota absoluta.
 *
 * Una celda es "transitable" si su tile tiene marcado el campo
 * "transitable" en el TileSet (caverna, plataforma y puerta en el catálogo del proyecto).
 *
 * Esta primera heuristica es la CONECTIVIDAD:
 *   conectividad = celdas de la mayor zona conexa / celdas transitables totales
 *
 * EJEMPLO (. = no transitable, P y V = transitables):
 *
 *     P P P .
 *     . . P V
 *     P . . .
 *
 * Hay 6 celdas transitables. Cinco estan unidas (las dos filas de arriba) y
 * una queda aislada abajo a la izquierda. Conectividad = 5 / 6 = 0,83.
 * Si todo estuviera unido valdria 1; si no hubiera ninguna, 0.
 */
public static class Heuristics
{
    // ========================================================
    // TODO 1: ¿ES TRANSITABLE ESTA CELDA?
    // ========================================================
    /*
     * OBJETIVO:
     * Responder si la celda (x,y) es transitable.
     *
     * Hay que cuidar dos casos antes de mirar el TileSet:
     * - Una celda vacia (valor -1) NO es transitable.
     * - Un tile cuyo indice no existe en el TileSet tampoco lo es.
     *
     * Si el tile es valido, la respuesta es el campo "transitable" de su
     * definicion: tileSet.Tiles[tile].transitable
     */
    private static bool IsWalkable(MapGrid grid, TileSet tileSet, int x, int y)
    {
        int tile = grid.GetTiles(x,y);

        if (tile < 0 || tile >= tileSet.Tiles.Count)
        {
            return false;
        }
        return tileSet.Tiles[tile].transitable;
    }

    // ========================================================
    // TODO 2: LA MAYOR ZONA CONEXA
    // ========================================================
    /*
     * OBJETIVO:
     * Encontrar la zona mas grande de celdas transitables que estan unidas
     * entre si, con vecinos ortogonales (arriba, abajo, izquierda, derecha;
     * las diagonales NO cuentan, no se puede caminar en diagonal).
     *
     * Es "pintar con el balde": se toma una celda transitable que todavia no
     * se visito y se pinta desde ahi hacia afuera, celda por celda, hasta
     * que no queda ningun vecino transitable sin pintar. Esa pintada es UNA
     * zona. Se repite con la siguiente celda sin visitar, y nos quedamos con
     * la zona de mayor tamaño.
     *
     * Devuelve el tamaño de la mayor zona, deja marcadas sus celdas en
     * "principal" (otras heuristicas la van a necesitar) y entrega por
     * "totalTransitables" cuantas celdas transitables hay en todo el mapa.
     *
     * Pistas:
     * - Se usa una Queue<Vector2Int> (la misma idea que la cola de arcos del WFC).
     * - TileSet.Offsets tiene 8 direcciones; las 4 primeras son las ortogonales.
     * - Antes de preguntar si un vecino es transitable, comprobar que esta
     *   dentro del mapa (0 <= nx < Width y 0 <= ny < Height).
     * - "visitado" evita pintar dos veces la misma celda.
     * - totalTransitables se cuenta una vez por cada celda transitable del
     *   mapa, la haya visitado ya una zona anterior o no.
     * - Cuando aparece una zona mas grande que la mejor hasta ahora,
     *   "principal" se limpia (Array.Clear) y se marca con las celdas nuevas.
     */
    private static int LargestComponent(MapGrid grid, TileSet tileSet, bool[,] principal, out int totalTransitables)
    {
        var visitado = new bool[grid.Width, grid.Height];
        int mejor = 0;
        totalTransitables = 0;

        for(int x = 0; x < grid.Width;x++)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                if (!IsWalkable(grid, tileSet, x, y))
                {
                    continue;
                }

                totalTransitables++;

                if (visitado[x, y])
                {
                    continue;
                }

                var cola = new Queue<Vector2Int>();
                var celdas = new List<Vector2Int>();
                visitado[x, y] = true;
                cola.Enqueue(new Vector2Int(x, y));

                while(cola.Count > 0)
                {
                    var actual = cola.Dequeue();
                    celdas.Add(actual);

                    for (int d = 0; d < 4; d++)
                    {
                        int nx = actual.x + TileSet.Offsets[d].x;
                        int ny = actual.y + TileSet.Offsets[d].y;

                        bool dentro = nx >= 0 && nx < grid.Width && ny>= 0 && ny < grid.Height;

                        if(dentro && IsWalkable(grid,tileSet,nx,ny) && !visitado[nx,ny])
                        {
                            visitado[nx, ny] = true;
                            cola.Enqueue(new Vector2Int(nx, ny));
                        }

                    }
                }

                if (celdas.Count > mejor)
                {
                    mejor = celdas.Count;
                    System.Array.Clear(principal, 0, principal.Length);

                    foreach (var celda in celdas) 
                    {
                        principal[celda.x,celda.y] = true;
                    }
                }
            }
        }

        return mejor;
    }

    // ========================================================
    // TODO 3: LA HEURISTICA DE CONECTIVIDAD
    // ========================================================
    /*
     * OBJETIVO:
     * Devolver (celdas de la mayor zona) / (celdas transitables totales).
     *
     * Cuidados:
     * - Si no hay ninguna celda transitable, devolver 0 (y no dividir por cero).
     * - Dividir dos int en C# trunca el resultado (5 / 6 da 0). Hay que
     *   convertir uno de los dos a float antes de dividir.
     */
    public static float Connectivity(MapGrid grid, TileSet tileSet)
    {
        var principal = new bool[grid.Width, grid.Height];
        int mayor = LargestComponent(grid, tileSet, principal, out int total);

        if (total == 0)
        {
            return 0;
        }
        return (float)mayor / total;

    }
    public static float Coverage(MapGrid grid, TileSet tileSet)
    {
        var principal = new bool[grid.Width, grid.Height];
        LargestComponent(grid, tileSet, principal, out int total);

        if (total == 0)
        {
            return 0;
        }

        int columnas = 0;
        for (int x = 0; x < grid.Width; x++)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                if (principal[x,y])
                {
                    columnas++;
                    break;
                }
            }
        }

        int filas = 0;

        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (principal[x, y])
                {
                    filas++;
                    break;
                }
            }
        }
        float coberturaX = (float)columnas / grid.Width;
        float coberturaY = (float)filas / grid.Height;

        return Mathf.Sqrt(coberturaX * coberturaY);
    }

    private static bool IsLoose(MapGrid grid, int x, int y)
    {
        int tile = grid.GetTiles(x, y);

        for (int d = 0; d < 4; d++)
        {
            int nx = x + TileSet.Offsets[d].x;
            int ny = y + TileSet.Offsets[d].y;

            bool dentro = nx >= 0 && nx < grid.Width && ny >= 0 && ny < grid.Height;

            if (dentro && grid.GetTiles(nx, ny) == tile)
            {
                return false;
            }
        }

        return true;
    }

    public static float Cleanliness(MapGrid grid)
    {
        int pintadas = 0;
        int sueltas = 0;

        for (int x = 0; x < grid.Width; x++)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                if (grid.GetTiles(x, y) == MapGrid.Vacio)
                {
                    continue;
                }

                pintadas++;

                if (IsLoose(grid, x, y))
                {
                    sueltas++;
                }
            }
        }

        if (pintadas == 0)
        {
            return 0;
        }

        return 1f - (float)sueltas/pintadas;
    }

}

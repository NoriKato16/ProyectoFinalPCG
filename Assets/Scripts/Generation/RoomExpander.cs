using System.Collections.Generic;
using Laboratorios.Lab10.WaveFunctionCollapse;

/*
 * ========================================================
 * DE SALAS A TILES
 * ========================================================
 *
 * El mapa tiene DOS niveles:
 *
 *   - Grilla de SALAS (macro): cada celda es un tipo de sala (macizo, sala, pasillo...).
 *     Es lo que el WFC y Markov generan, aprendiendo de una matriz de ejemplo.
 *   - Grilla de TILES (fina): lo que se pinta, se evalua y se construye en la escena.
 *
 * Cada celda de salas se expande a un BLOQUE de BlockWidth x BlockHeight tiles usando
 * plantillas. Este archivo contiene esas plantillas y la regla de conexion.
 *
 * TIPOS DE SALA (por el primer caracter de su id en el TileSet de salas):
 *   M macizo (roca)      S sala grande       H pasillo horizontal
 *   V pasillo vertical   X cruce de pasillos
 *
 * Cada tipo tiene SALIDAS (N, E, S, O). Dos salas vecinas quedan CONECTADAS solo si ambas
 * tienen salida hacia la otra. Un pasillo que da a un macizo termina cerrado con roca.
 * Hacia una sala todavia sin planear la salida queda abierta, para poder unirse despues.
 *
 * AL CAMBIAR PARTE DEL MAPA solo se reescriben las salas autorizadas; las demas no se tocan.
 *
 * TILES que usan las plantillas (se buscan por id en el TileSet de tiles):
 *   R roca (paredes)   V caverna (interior)   D puerta   P plataforma   A agua
 *
 * Coordenadas locales de un bloque: lx 0..BlockWidth-1 hacia la derecha, ly 0..BlockHeight-1
 * hacia arriba (ly = 0 es el suelo del bloque).
 */
public static class RoomExpander
{
    public const int BlockWidth = 9;
    public const int BlockHeight = 7;

    // Orden igual al de TileSet.Offsets: Norte, Este, Sur, Oeste.
    private const int North = 0, East = 1, South = 2, West = 3;

    // Tiles de plantilla ya resueltos a indices del TileSet de tiles.
    public class FineTiles
    {
        public int wall, open, door, platform, water;

        public static bool TryResolve(TileSet fine, out FineTiles result, out string error)
        {
            result = null;
            error = null;

            int wall = IndexOf(fine, "R");
            int open = IndexOf(fine, "V");

            if (wall < 0 || open < 0)
            {
                error = "El TileSet de tiles necesita tiles con id R (roca) y V (caverna) para construir las salas.";
                return false;
            }

            // Puerta, plataforma y agua son opcionales: si faltan, se usa el interior o la pared.
            int door = IndexOf(fine, "D");
            int platform = IndexOf(fine, "P");
            int water = IndexOf(fine, "A");

            result = new FineTiles
            {
                wall = wall,
                open = open,
                door = door >= 0 ? door : open,
                platform = platform >= 0 ? platform : wall,
                water = water >= 0 ? water : open
            };
            return true;
        }

        private static int IndexOf(TileSet ts, string id)
        {
            for (int i = 0; i < ts.Tiles.Count; i++)
            {
                if (ts.Tiles[i].id == id)
                {
                    return i;
                }
            }

            return -1;
        }
    }

    // ---------- Salidas de cada tipo ----------

    public static char IdOf(TileSet macroTiles, int tile)
    {
        if (tile < 0 || tile >= macroTiles.Tiles.Count || string.IsNullOrEmpty(macroTiles.Tiles[tile].id))
        {
            return 'M';
        }

        return macroTiles.Tiles[tile].id[0];
    }

    // true si el tipo tiene salida hacia ese lado (N, E, S, O).
    public static bool HasSocket(char id, int side)
    {
        switch (id)
        {
            case 'S':
            case 'X':
                return true;
            case 'H':
                return side == East || side == West;
            case 'V':
                return side == North || side == South;
            default:
                return false;
        }
    }

    // Conexion entre dos salas vecinas: las dos deben tener salida hacia la otra.
    public static bool IsConnected(MapGrid macro, TileSet macroTiles, int mx, int my, int side)
    {
        int nx = mx + TileSet.Offsets[side].x;
        int ny = my + TileSet.Offsets[side].y;

        if (nx < 0 || nx >= macro.Width || ny < 0 || ny >= macro.Height)
        {
            return false;
        }

        char a = IdOf(macroTiles, macro.GetTiles(mx, my));
        char b = IdOf(macroTiles, macro.GetTiles(nx, ny));

        // Una celda sin planear (vacia) cuenta como cerrada.
        if (macro.GetTiles(mx, my) < 0 || macro.GetTiles(nx, ny) < 0)
        {
            return false;
        }

        return HasSocket(a, side) && HasSocket(b, (side + 2) % 4);
    }

    // Hay puerta en una conexion si alguna de las dos salas es una sala grande o si cambia de region.
    private static bool NeedsDoor(MapGrid macro, TileSet macroTiles, int mx, int my, int side)
    {
        int nx = mx + TileSet.Offsets[side].x;
        int ny = my + TileSet.Offsets[side].y;

        bool conSala = IdOf(macroTiles, macro.GetTiles(mx, my)) == 'S' || IdOf(macroTiles, macro.GetTiles(nx, ny)) == 'S';
        bool cambiaRegion = macro.GetRegion(mx, my) != macro.GetRegion(nx, ny);
        return conSala || cambiaRegion;
    }

    // La puerta de una conexion la dibuja un solo bloque: el del Oeste (conexion E-O) o el del Sur (N-S).
    private static bool OwnsDoor(int side)
    {
        return side == East || side == North;
    }

    // ---------- Expansion ----------

    // Genera todos los bloques desde cero a partir de las salas.
    public static void ExpandAll(MapGrid fine, MapGrid macro, TileSet macroTiles, FineTiles tiles, int mapSeed)
    {
        for (int mx = 0; mx < macro.Width; mx++)
        {
            for (int my = 0; my < macro.Height; my++)
            {
                ExpandBlock(fine, macro, macroTiles, tiles, mx, my, mapSeed);
            }
        }
    }

    /*
     * Rehace SOLO los bloques marcados en "rewrite": las salas que el diseñador autorizo a cambiar.
     * Ningun otro bloque se toca, ni sus paredes, ni sus puertas, ni los retoques hechos a mano.
     * Por eso, en el borde con una sala que no se rehace, es el bloque nuevo el que se adapta a como
     * esta la vecina (ver las aberturas en ExpandBlock).
     */
    public static void RewriteBlocks(MapGrid fine, MapGrid before, MapGrid after, bool[,] rewrite,
        TileSet macroTiles, FineTiles tiles, int mapSeed)
    {
        for (int mx = 0; mx < after.Width; mx++)
        {
            for (int my = 0; my < after.Height; my++)
            {
                if (!rewrite[mx, my] || after.IsBlocked(mx, my))
                {
                    continue;
                }

                // En una sala que estaba sin planear, lo que haya pintado lo hizo el diseñador: se conserva.
                var pintado = before.GetTiles(mx, my) < 0 ? PaintedCells(fine, mx, my) : null;

                ExpandBlock(fine, after, macroTiles, tiles, mx, my, mapSeed, rewrite);

                if (pintado != null)
                {
                    foreach (var (x, y, tile) in pintado)
                    {
                        fine.SetTiles(x, y, tile);
                    }
                }
            }
        }
    }

    /*
     * El diseñador dibuja o borra UNA sala a mano: se rehace ese bloque y, en las vecinas, solo se abre
     * o se cierra el hueco de paso que da a la sala dibujada. El resto de las vecinas no cambia.
     * Las vecinas protegidas no se tocan en absoluto.
     */
    public static void ApplySketch(MapGrid fine, MapGrid macro, int mx, int my, TileSet macroTiles, FineTiles tiles, int mapSeed)
    {
        // Vecinas con sala y sin proteger: pueden ajustar su hueco, asi que se conectan por el tipo de sala.
        var ajustables = new bool[macro.Width, macro.Height];
        ajustables[mx, my] = true;

        for (int side = 0; side < 4; side++)
        {
            if (TryNeighbor(macro, mx, my, side, out int nx, out int ny))
            {
                ajustables[nx, ny] = macro.GetTiles(nx, ny) >= 0 && !macro.IsBlocked(nx, ny);
            }
        }

        ExpandBlock(fine, macro, macroTiles, tiles, mx, my, mapSeed, ajustables);

        // Al borrar una sala, las vecinas quedan como estaban.
        if (macro.GetTiles(mx, my) < 0)
        {
            return;
        }

        for (int side = 0; side < 4; side++)
        {
            if (!TryNeighbor(macro, mx, my, side, out int nx, out int ny) || !ajustables[nx, ny])
            {
                continue;
            }

            int vuelta = (side + 2) % 4;

            if (!HasSocket(IdOf(macroTiles, macro.GetTiles(nx, ny)), vuelta))
            {
                continue;
            }

            int hueco = tiles.wall;

            if (IsConnected(macro, macroTiles, nx, ny, vuelta))
            {
                hueco = OwnsDoor(vuelta) && NeedsDoor(macro, macroTiles, nx, ny, vuelta) ? tiles.door : tiles.open;
            }

            FillDoorway(fine, nx, ny, vuelta, hueco);
        }
    }

    // rewrite: bloques que se estan rehaciendo (null = todos).
    public static void ExpandBlock(MapGrid fine, MapGrid macro, TileSet macroTiles, FineTiles t, int mx, int my, int mapSeed, bool[,] rewrite = null)
    {
        int ox = mx * BlockWidth;
        int oy = my * BlockHeight;
        int tile = macro.GetTiles(mx, my);

        // Celda de salas vacia: el bloque queda como lienzo sin pintar.
        if (tile < 0)
        {
            Fill(fine, ox, oy, 0, BlockWidth - 1, 0, BlockHeight - 1, MapGrid.Vacio);
            return;
        }

        char id = IdOf(macroTiles, tile);
        Fill(fine, ox, oy, 0, BlockWidth - 1, 0, BlockHeight - 1, t.wall);

        // 1. Interior segun el tipo.
        switch (id)
        {
            case 'S':
                Fill(fine, ox, oy, 1, 7, 1, 5, t.open);
                RoomVariant(fine, ox, oy, t, Variant(mapSeed, mx, my, 4));
                break;
            case 'H':
                Fill(fine, ox, oy, 1, 7, 1, 3, t.open);
                break;
            case 'V':
                Fill(fine, ox, oy, 3, 5, 1, 5, t.open);
                Steps(fine, ox, oy, t);
                break;
            case 'X':
                Fill(fine, ox, oy, 1, 7, 1, 3, t.open);
                Fill(fine, ox, oy, 3, 5, 1, 5, t.open);
                break;
            default:
                return;   // macizo: todo roca
        }

        // 2. Aberturas (con puerta si corresponde).
        for (int side = 0; side < 4; side++)
        {
            if (!HasSocket(id, side) || !TryNeighbor(macro, mx, my, side, out int nx, out int ny))
            {
                continue;
            }

            int vuelta = (side + 2) % 4;
            bool vecinaSeRehace = rewrite == null || rewrite[nx, ny];

            // Con una vecina que tambien se rehace mandan los tipos de sala. Con una que NO se rehace mandan sus
            // tiles: se abre solo si ella tiene hueco (o todavia es lienzo vacio, para poder unirse despues).
            bool hayPaso = vecinaSeRehace
                ? IsConnected(macro, macroTiles, mx, my, side)
                : DoorwayHas(fine, nx, ny, vuelta, c => c != t.wall);

            if (!hayPaso)
            {
                continue;
            }

            // Una sola puerta por paso: si la vecina que no se rehace ya la tiene, aqui no se pone otra.
            bool conPuerta = NeedsDoor(macro, macroTiles, mx, my, side)
                && (vecinaSeRehace ? OwnsDoor(side) : !DoorwayHas(fine, nx, ny, vuelta, c => c == t.door));

            FillDoorway(fine, mx, my, side, conPuerta ? t.door : t.open);
        }
    }

    // ---------- Huecos de paso entre bloques ----------

    private static bool TryNeighbor(MapGrid macro, int mx, int my, int side, out int nx, out int ny)
    {
        nx = mx + TileSet.Offsets[side].x;
        ny = my + TileSet.Offsets[side].y;
        return nx >= 0 && nx < macro.Width && ny >= 0 && ny < macro.Height;
    }

    // Las 3 celdas del borde de un bloque por donde se pasa hacia ese lado (coordenadas locales).
    private static void Doorway(int side, out int x0, out int x1, out int y0, out int y1)
    {
        switch (side)
        {
            case West: x0 = x1 = 0; y0 = 1; y1 = 3; break;
            case East: x0 = x1 = BlockWidth - 1; y0 = 1; y1 = 3; break;
            case South: x0 = 3; x1 = 5; y0 = y1 = 0; break;
            default: x0 = 3; x1 = 5; y0 = y1 = BlockHeight - 1; break;
        }
    }

    private static bool DoorwayHas(MapGrid fine, int mx, int my, int side, System.Predicate<int> condicion)
    {
        Doorway(side, out int x0, out int x1, out int y0, out int y1);

        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                if (condicion(fine.GetTiles(mx * BlockWidth + x, my * BlockHeight + y)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void FillDoorway(MapGrid fine, int mx, int my, int side, int tile)
    {
        Doorway(side, out int x0, out int x1, out int y0, out int y1);
        Fill(fine, mx * BlockWidth, my * BlockHeight, x0, x1, y0, y1, tile);
    }

    private static List<(int x, int y, int tile)> PaintedCells(MapGrid fine, int mx, int my)
    {
        var celdas = new List<(int, int, int)>();

        for (int x = mx * BlockWidth; x < (mx + 1) * BlockWidth; x++)
        {
            for (int y = my * BlockHeight; y < (my + 1) * BlockHeight; y++)
            {
                if (fine.GetTiles(x, y) != MapGrid.Vacio)
                {
                    celdas.Add((x, y, fine.GetTiles(x, y)));
                }
            }
        }

        return celdas;
    }

    // Variantes de sala (siempre iguales para el mismo bloque y la misma semilla del mapa).
    private static void RoomVariant(MapGrid fine, int ox, int oy, FineTiles t, int variant)
    {
        switch (variant)
        {
            case 1:   // plataformas altas a los lados
                Fill(fine, ox, oy, 1, 2, 4, 4, t.platform);
                Fill(fine, ox, oy, 6, 7, 4, 4, t.platform);
                break;
            case 2:   // charco de agua en el suelo
                Fill(fine, ox, oy, 5, 7, 1, 1, t.water);
                break;
            case 3:   // escalones
                Fill(fine, ox, oy, 2, 3, 2, 2, t.platform);
                Fill(fine, ox, oy, 5, 6, 3, 3, t.platform);
                break;
        }
    }

    // Plataformas de un solo sentido que permiten trepar un pasillo vertical.
    private static void Steps(MapGrid fine, int ox, int oy, FineTiles t)
    {
        Fill(fine, ox, oy, 3, 4, 2, 2, t.platform);
        Fill(fine, ox, oy, 4, 5, 4, 4, t.platform);
    }

    private static int Variant(int mapSeed, int mx, int my, int count)
    {
        int hash = unchecked((mapSeed * 73856093) ^ (mx * 19349663) ^ (my * 83492791));
        return (hash & int.MaxValue) % count;
    }

    private static void Fill(MapGrid fine, int ox, int oy, int x0, int x1, int y0, int y1, int tile)
    {
        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                fine.SetTiles(ox + x, oy + y, tile);
            }
        }
    }

    // ---------- Utilidades de salas (para heuristicas y pruebas) ----------

    // Tamaño de la grilla de tiles que corresponde a una grilla de salas.
    public static void FineSize(int macroWidth, int macroHeight, out int width, out int height)
    {
        width = macroWidth * BlockWidth;
        height = macroHeight * BlockHeight;
    }
}

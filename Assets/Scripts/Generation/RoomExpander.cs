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

    // Resume lo que define el aspecto de un bloque (tipo, salidas y puertas); si no cambia, no hace falta rehacerlo.
    public static int Signature(MapGrid macro, TileSet macroTiles, int mx, int my)
    {
        int signature = (macro.GetTiles(mx, my) + 2) << 12;

        for (int side = 0; side < 4; side++)
        {
            if (IsConnected(macro, macroTiles, mx, my, side))
            {
                signature |= 1 << side;

                if (OwnsDoor(side) && NeedsDoor(macro, macroTiles, mx, my, side))
                {
                    signature |= 1 << (4 + side);
                }
            }
        }

        return signature;
    }

    // ---------- Expansion ----------

    // Rehace todos los bloques de la grilla de tiles.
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

    // Rehace solo los bloques cuyo aspecto cambio entre "antes" y "despues". Los bloques protegidos no se tocan.
    public static int ExpandChanged(MapGrid fine, MapGrid before, MapGrid after, TileSet macroTiles, FineTiles tiles, int mapSeed)
    {
        int rehechos = 0;

        for (int mx = 0; mx < after.Width; mx++)
        {
            for (int my = 0; my < after.Height; my++)
            {
                if (after.IsBlocked(mx, my))
                {
                    continue;
                }

                if (Signature(before, macroTiles, mx, my) == Signature(after, macroTiles, mx, my))
                {
                    continue;
                }

                ExpandBlock(fine, after, macroTiles, tiles, mx, my, mapSeed);
                rehechos++;
            }
        }

        return rehechos;
    }

    public static void ExpandBlock(MapGrid fine, MapGrid macro, TileSet macroTiles, FineTiles t, int mx, int my, int mapSeed)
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

        // 2. Aberturas hacia los vecinos conectados (con puerta si corresponde).
        for (int side = 0; side < 4; side++)
        {
            if (!IsConnected(macro, macroTiles, mx, my, side))
            {
                continue;
            }

            int gap = OwnsDoor(side) && NeedsDoor(macro, macroTiles, mx, my, side) ? t.door : t.open;

            switch (side)
            {
                case West:  Fill(fine, ox, oy, 0, 0, 1, 3, gap); break;
                case East:  Fill(fine, ox, oy, BlockWidth - 1, BlockWidth - 1, 1, 3, gap); break;
                case South: Fill(fine, ox, oy, 3, 5, 0, 0, gap); break;
                case North: Fill(fine, ox, oy, 3, 5, BlockHeight - 1, BlockHeight - 1, gap); break;
            }
        }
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

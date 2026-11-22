using System;
using System.Collections.Generic;
using Laboratorios.Lab10.WaveFunctionCollapse;

public class MarkovRegionGenerator : IRegionGenerator
{
    private const int East = (int)WFCDirection.East;
    private const int North = (int)WFCDirection.North;
    private const int CardinalDirections = 4;

    public GenerationResult GenerateRegion(MapGrid grid, bool[,] editableMask, TileSet tileSet, int seed)
    {
        if (tileSet == null || !tileSet.HasSample)
        {
            return new GenerationResult { Message = "El TileSet no tiene una matriz aprendida." };
        }

        if (editableMask == null || editableMask.GetLength(0) != grid.Width ||
            editableMask.GetLength(1) != grid.Height)
        {
            return new GenerationResult { Message = "La máscara no coincide con el mapa." };
        }

        var candidates = tileSet.CandidatosDisponibles();
        if (candidates.Count == 0)
        {
            return new GenerationResult { Message = "No hay terrenos habilitados en la matriz de entrenamiento." };
        }

        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int tile = grid.GetTiles(x, y);
                if (!editableMask[x, y] && (tile < 0 || tile >= tileSet.Tiles.Count))
                {
                    return new GenerationResult { Message = $"La celda fija ({x}, {y}) está vacía o tiene un terreno inválido." };
                }
            }
        }

        var draft = grid.Clone();
        var random = new Random(seed);
        var trigrams = LearnTrigrams(tileSet.Sample);
        var bottomFrequencies = new int[tileSet.Tiles.Count];
        for (int column = 0; column < tileSet.Width; column++)
        {
            bottomFrequencies[tileSet.Sample[column, 0]]++;
        }

        int generated = 0;

        // Recorremos de abajo hacia arriba y de izquierda a derecha para que
        // ambos vecinos del contexto ya estén resueltos al elegir el terreno.
        for (int y = 0; y < grid.Height; y++)
        {
            int x = 0;
            while (x < grid.Width)
            {
                if (!editableMask[x, y])
                {
                    x++;
                    continue;
                }

                int start = x;
                while (x < grid.Width && editableMask[x, y])
                {
                    x++;
                }

                var viable = FindViableTiles(grid, editableMask, tileSet, candidates, y, start, x);
                if (viable == null)
                {
                    return new GenerationResult
                    {
                        Message = $"No hay transiciones compatibles en la fila {y}, entre las columnas {start} y {x - 1}.",
                        Contradictions = 1
                    };
                }

                int left = start > 0 ? grid.GetTiles(start - 1, y) : MapGrid.Vacio;
                for (int column = start; column < x; column++)
                {
                    int below = y > 0 ? draft.GetTiles(column, y - 1) : MapGrid.Vacio;
                    left = DrawTile(viable[column - start], left, below, tileSet, trigrams, bottomFrequencies, random);
                    draft.SetTiles(column, y, left);
                    generated++;
                }
            }
        }

        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (editableMask[x, y])
                {
                    grid.SetTiles(x, y, draft.GetTiles(x, y));
                }
            }
        }

        return new GenerationResult
        {
            Success = true,
            Message = "Generación con Markov completada.",
            Observations = generated
        };
    }

    private static List<int>[] FindViableTiles(MapGrid grid, bool[,] mask, TileSet tileSet,
        List<int> candidates, int y, int start, int end)
    {
        // Un pase de derecha a izquierda descarta terrenos desde los que no se
        // puede terminar el tramo. El muestreo sigue usando las transiciones al Este.
        var viable = new List<int>[end - start];
        for (int x = end - 1; x >= start; x--)
        {
            var options = new List<int>();
            List<int> next = x + 1 < end ? viable[x + 1 - start] : null;

            foreach (int tile in candidates)
            {
                if (!FitsFixedNeighbors(grid, mask, tileSet, x, y, tile))
                {
                    continue;
                }

                if (next == null || next.Exists(neighbor => tileSet.Weights[East, tile, neighbor] > 0))
                {
                    options.Add(tile);
                }
            }

            if (options.Count == 0)
            {
                return null;
            }

            viable[x - start] = options;
        }

        return viable;
    }

    private static bool FitsFixedNeighbors(MapGrid grid, bool[,] mask, TileSet tileSet, int x, int y, int tile)
    {
        for (int direction = 0; direction < CardinalDirections; direction++)
        {
            int nx = x + TileSet.Offsets[direction].x;
            int ny = y + TileSet.Offsets[direction].y;

            if (nx < 0 || nx >= grid.Width || ny < 0 || ny >= grid.Height || mask[nx, ny])
            {
                continue;
            }

            int neighbor = grid.GetTiles(nx, ny);
            if (tileSet.Weights[direction, tile, neighbor] <= 0)
            {
                return false;
            }
        }

        return true;
    }

    private static Dictionary<(int left, int below, int tile), int> LearnTrigrams(int[,] sample)
    {
        var counts = new Dictionary<(int left, int below, int tile), int>();
        for (int y = 1; y < sample.GetLength(1); y++)
        {
            for (int x = 1; x < sample.GetLength(0); x++)
            {
                var pattern = (sample[x - 1, y], sample[x, y - 1], sample[x, y]);
                counts.TryGetValue(pattern, out int count);
                counts[pattern] = count + 1;
            }
        }

        return counts;
    }

    private static int DrawTile(List<int> options, int left, int below, TileSet tileSet,
        Dictionary<(int left, int below, int tile), int> trigrams, int[] bottomFrequencies, Random random)
    {
        var weights = new double[options.Count];
        double total = 0;
        for (int i = 0; i < options.Count; i++)
        {
            // En el interior, el conteo conjunto estima P(terreno | izquierda, abajo).
            // En la fila inferior, combina el borde aprendido con la transición horizontal.
            int tile = options[i];
            weights[i] = below == MapGrid.Vacio
                ? bottomFrequencies[tile] * HorizontalWeight(left, tile, tileSet)
                : trigrams.GetValueOrDefault((left, below, tile));
            total += weights[i];
        }

        if (total == 0)
        {
            // Si el trigrama no tiene opciones viables, combina las transiciones
            // por separado. En los bordes solo se usa el vecino que exista.
            for (int i = 0; i < options.Count; i++)
            {
                int tile = options[i];
                double horizontal = HorizontalWeight(left, tile, tileSet);
                double vertical = below == MapGrid.Vacio ? 1 : tileSet.Weights[North, below, tile];
                weights[i] = below == MapGrid.Vacio && left == MapGrid.Vacio
                    ? tileSet.Global(tile)
                    : horizontal * vertical;
                total += weights[i];
            }
        }

        if (total == 0)
        {
            // El contexto inferior generado es una preferencia. Si resulta
            // incompatible, conserva la continuidad horizontal y los límites fijos.
            for (int i = 0; i < options.Count; i++)
            {
                int tile = options[i];
                weights[i] = left == MapGrid.Vacio ? tileSet.Global(tile) : tileSet.Weights[East, left, tile];
                total += weights[i];
            }
        }

        double roll = random.NextDouble() * total;
        int last = MapGrid.Vacio;
        for (int i = 0; i < options.Count; i++)
        {
            double weight = weights[i];
            if (weight <= 0)
            {
                continue;
            }

            last = options[i];
            roll -= weight;
            if (roll < 0)
            {
                return last;
            }
        }

        return last;
    }

    private static double HorizontalWeight(int left, int tile, TileSet tileSet)
    {
        return left == MapGrid.Vacio ? 1 : tileSet.Weights[East, left, tile];
    }
}

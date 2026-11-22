using System;
using System.Collections.Generic;
using Laboratorios.Lab10.WaveFunctionCollapse;
using UnityEngine;

public enum WFCPhase { NotInitialized, ReadyToObserve, Propagating, Completed, Contradiction, Failed, LimitReached }
public enum WFCNeighborhood { Cardinal = 4, Moore = 8 }

/*
 * ========================================================
 * WFC POR REGIONES (adaptado de WFCGenerator del Lab 8)
 * ========================================================
 *
 * Mismo algoritmo del Lab 8: observacion por menor entropia,
 * propagacion por arcos y backtracking con pila de decisiones.
 *
 * DIFERENCIAS:
 * 1. Es una clase C# comun, no un MonoBehaviour: se ejecuta
 *    completa y de una vez dentro de un click del editor.
 * 2. Solo regenera las celdas marcadas en editableMask. El resto
 *    del mapa entra como contexto fijo: un dominio de un solo tile.
 *
 * Lo nuevo esta en los bloques TODO 1, 2 y 3. El resto se
 * reutiliza sin cambios desde el Lab 8.
 */
public class WFCRegionGenerator : IRegionGenerator
{
    private readonly int connections;
    private readonly int maxBacktracks;

    private TileSet tileSet;
    private int width;
    private int height;
    private bool[,] editable;

    private List<int>[,] domains;
    private bool[,,] compatible;
    private readonly Queue<WFCArc> pendingArcs = new Queue<WFCArc>();
    private readonly Stack<WFCDecision> decisions = new Stack<WFCDecision>();

    private System.Random random;
    private bool firstObservation;

    private struct WFCArc
    {
        public int x, y, direction;

        public WFCArc(int x, int y, int direction)
        {
            this.x = x;
            this.y = y;
            this.direction = direction;
        }
    }

    private class WFCDecision
    {
        public Vector2Int cell;
        public List<int>[,] snapshot;
        public List<int> remaining;
    }

    public int Connections => connections;
    public int Observations { get; private set; }
    public int PropagatedArcs { get; private set; }
    public int Backtracks { get; private set; }
    public int Contradictions { get; private set; }
    public int PendingArcs => pendingArcs.Count;
    public bool IsInitialized => domains != null;
    public bool Finished => Phase == WFCPhase.Completed || Phase == WFCPhase.Failed || Phase == WFCPhase.LimitReached;
    public WFCPhase Phase { get; private set; } = WFCPhase.NotInitialized;
    public string Status { get; private set; } = "";

    public WFCRegionGenerator(WFCNeighborhood neighborhood = WFCNeighborhood.Cardinal, int maxBacktracks = 10000)
    {
        connections = (int)neighborhood;
        this.maxBacktracks = maxBacktracks;
    }

    // ========================================================
    // TODO 3: GENERAR LA REGION
    // ========================================================
    /*
     * OBJETIVO:
     * Equivale a Initialize() + el loop de Step() del Lab 8, pero
     * todo en una sola llamada (sin Update ni estado entre frames).
     *
     * Si termina en Completed, copiar al MapGrid SOLO las celdas
     * editables. Si falla, el MapGrid no se toca.
     * Siempre devolver un GenerationResult con el estado final.
     */
    public GenerationResult GenerateRegion(MapGrid grid, bool[,] editableMask, TileSet tileSet, int seed)
    {
        if (tileSet == null || !tileSet.HasSample)
        {
            return new GenerationResult { Success = false, Message = "TileSet sin matriz aprendida" };
        }

        if (editableMask.GetLength(0) != grid.Width || editableMask.GetLength(1) != grid.Height)
        {
            return new GenerationResult { Success = false, Message = "La mascara no coincide con el mapa" };
        }

        Clear();
        this.tileSet = tileSet;
        width = grid.Width;
        height = grid.Height;
        editable = editableMask;
        random = new System.Random(seed);
        firstObservation = false;
        Observations = 0;
        PropagatedArcs = 0;
        Backtracks = 0;
        Contradictions = 0;

        if(!InicializarDominios(grid))
        {
            return new GenerationResult { Success = false, Message = Status };
        }
        BuildPropagator();

        for(int x = 0; x < width; x++)
        {
            for(int y = 0; y < height; y++)
            {
                EnqueueOutgoing(x,y);
            }
        }
        Phase = PendingArcs > 0 ? WFCPhase.Propagating : WFCPhase.ReadyToObserve;
        CheckCompletion();

        try
        {
            while(!Finished)
            {
                Step();
            }
        }
        catch (Exception ex)
        {

            return new GenerationResult { Success = false, Message = ex.Message };
        }

        if(Phase == WFCPhase.Completed)
        {
            for(int x = 0; x < width; x++)
            {
                for(int y = 0; y < height; y++)
                {
                    if (editable[x,y])
                    {
                        grid.SetTiles(x,y,GetResolvedTile(x,y));
                    }
                }
            }
        }

        return new GenerationResult
        {
            Success = Phase == WFCPhase.Completed,
            Message = Status,
            Observations = Observations,
            Backtracks = Backtracks,
            Contradictions = Contradictions
        };

    }

    // ========================================================
    // TODO 1: DOMINIOS INICIALES CON MASCARA
    // ========================================================
    /*
     * OBJETIVO:
     * Reemplaza a PatternsFromSample() del Lab 8.
     * - Celda editable: arranca con todos los candidatos.
     * - Celda fija: arranca con un dominio de un solo tile, el que
     *   tiene hoy el MapGrid. Como ya tiene Count == 1, el resto del
     *   algoritmo la trata como "resuelta" sin cambiar nada mas.
     *
     * Retorna false (dejando el motivo en Status) si no hay
     * candidatos o si una celda fija tiene un tile invalido.
     */
    private bool InicializarDominios(MapGrid grid)
    {
       List<int> candidatos = tileSet.CandidatosDisponibles();

        if(candidatos.Count == 0)
        {
            Status = "No hay tiles habilitados";
            return false;
        }

        domains = new List<int>[width, height];

        for(int i = 0; i < width; i++)
        {
            for(int j = 0; j < height; j++)
            {
                if (editable[i, j])
                {
                    domains[i, j] = new List<int>(candidatos);
                }
                else
                {
                    int tileFijo = grid.GetTiles(i, j);

                    if(tileFijo < 0 || tileFijo >= tileSet.Tiles.Count )
                    {
                        Status = tileFijo == MapGrid.Vacio
                            ? "Hay una celda vacía fuera de la región a generar, en (" + i + ", " + j + ")."
                            : "Tile inválido (" + tileFijo + ") en (" + i + ", " + j + ").";
                        return false;
                    }

                    domains[i, j] = new List<int>();
                    domains[i, j].Add(tileFijo);
                }

            }
        }
        return true;
    }

    // ========================================================
    // RESTRICCIONES APRENDIDAS (sin cambios del Lab 8)
    // ========================================================
    private void BuildPropagator()
    {
        int count = tileSet.Tiles.Count;
        // compatible[d,a,b] solo cubre las direcciones del vecindario
        // ACTIVO de este generador (4 u 8), a diferencia de
        // tileSet.Weights, que siempre tiene las 8 direcciones
        // aprendidas -- por eso el primer loop va hasta "Connections",
        // no hasta 8.
        compatible = new bool[Connections, count, count];

        // Un par (a,b) se considera compatible en la direccion d si
        // alguna vez se observo esa combinacion en el entrenamiento
        // (probabilidad aprendida mayor a 0). Si nunca aparecio en la
        // muestra, no se admite durante la generacion.
        for (int i = 0; i < Connections; i++)
        {
            for (int j = 0; j < count; j++)
            {
                for (int k = 0; k < count; k++)
                {
                    compatible[i, j, k] = (tileSet.Weights[i, j, k] > 0);
                }
            }
        }
    }

    // ========================================================
    // OBSERVACION (sin cambios del Lab 8)
    // ========================================================
    private bool Observe()
    {
        if (Phase != WFCPhase.ReadyToObserve)
        {
            return false;
        }

        Vector2Int cell = firstObservation ? FindRandomUnresolvedCell() : FindLowestEntropy();

        if (cell.x < 0)
        {
            CheckCompletion();
            return false;
        }

        double[] weights = GetWeights(cell.x, cell.y);
        var remaining = new List<int>();

        foreach (int tile in domains[cell.x, cell.y])
        {
            if (weights[tile] > 0)
            {
                remaining.Add(tile);
            }
        }

        int chosen = ChooseWeightedPattern(remaining, weights);
        remaining.Remove(chosen);

        decisions.Push(new WFCDecision
        {
            cell = cell,
            snapshot = CopyDomains(domains),
            remaining = remaining
        });

        firstObservation = false;
        Collapse(cell, chosen);
        return true;
    }

    private Vector2Int FindRandomUnresolvedCell()
    {
        int seen = 0;
        Vector2Int selected = new Vector2Int(-1, -1);

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                if (domains[x, y].Count > 1 && random.Next(++seen) == 0)
                {
                    selected = new Vector2Int(x, y);
                }
            }
        }

        return selected;
    }

    private Vector2Int FindLowestEntropy()
    {
        double best = double.PositiveInfinity;
        Vector2Int selected = new Vector2Int(-1, -1);

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                if (domains[x, y].Count <= 1)
                {
                    continue;
                }

                double[] weights = GetWeights(x, y);
                double entropy = CalculateEntropy(domains[x, y], weights);
                entropy += random.NextDouble() * 1e-9;

                if (entropy < best)
                {
                    best = entropy;
                    selected = new Vector2Int(x, y);
                }
            }
        }

        return selected;
    }

    // ========================================================
    // PESOS DE OBSERVACION (sin cambios del Lab 8)
    // ========================================================
    public double[] GetWeights(int x, int y)
    {
        var weights = new double[tileSet.Tiles.Count];

        if (!IsInitialized || !IsInBounds(x, y))
        {
            return weights;
        }

        // Base temporal: pesos globales de los tiles aun permitidos.
        foreach (int tile in domains[x, y])
        {
            weights[tile] = tileSet.Global(tile);
        }

        // Si hay vecinos YA resueltos, vamos a reemplazar esos pesos
        // globales por el promedio de las probabilidades condicionales
        // aprendidas. Estos dos acumuladores sirven para ir juntando esa
        // evidencia antes de promediar al final.
        int vecinosResueltos = 0;
        double[] sumaPonderada = new double[tileSet.Tiles.Count];

        for (int i = 0; i < Connections; i++)
        {
            // Coordenadas del vecino en la direccion i: celda actual mas
            // el desplazamiento de esa direccion (mismo patron que en
            // CountNeighbors).
            int vecinoX = x + TileSet.Offsets[i].x;
            int vecinoY = y + TileSet.Offsets[i].y;

            // Solo aporta contexto un vecino que exista Y que ya este
            // resuelto (dominio con un unico patron) -- un vecino
            // todavia indeciso no dice nada sobre que deberia ir en (x,y).
            // Las celdas fijas (fuera de la mascara) entran aca siempre.
            if (IsInBounds(vecinoX, vecinoY) && domains[vecinoX, vecinoY].Count == 1)
            {
                int tileVecino = domains[vecinoX, vecinoY][0];

                // El vecino esta en la direccion "i" respecto de (x,y),
                // asi que (x,y) esta en la direccion OPUESTA respecto
                // del vecino. Por eso se consultan las probabilidades
                // aprendidas desde ese punto de vista invertido.
                var opuesta = TileSet.Opposite(i);

                // Para cada candidato que todavia es posible en (x,y),
                // sumamos "que tan probable es ese candidato, dado que
                // el vecino resuelto es tileVecino". Se va acumulando
                // por si hay varios vecinos resueltos (se promedia mas
                // abajo).
                foreach (var candidate in domains[x, y])
                {
                    sumaPonderada[candidate] += tileSet.Weights[opuesta, tileVecino, candidate];
                }
                vecinosResueltos++;
            }
        }

        // Si encontramos al menos un vecino resuelto, los pesos globales
        // de arriba se reemplazan por el PROMEDIO de las probabilidades
        // condicionales acumuladas. Si no hubo ningun vecino resuelto,
        // "weights" se queda con los pesos globales ya calculados.
        if (vecinosResueltos > 0)
        {
            foreach (var candidate in domains[x, y])
            {
                weights[candidate] = sumaPonderada[candidate] / vecinosResueltos;
            }
        }

        return weights;
    }

    // Entropia ponderada
    public static double CalculateEntropy(IReadOnlyList<int> domain, double[] weights)
    {
        double sum = 0;
        double weightedLog = 0;

        foreach (int tile in domain)
        {
            if (weights[tile] > 0)
            {
                sum += weights[tile];
                weightedLog += weights[tile] * Math.Log(weights[tile]);
            }
        }

        if (sum <= 0)
        {
            throw new InvalidOperationException("El dominio no tiene pesos positivos.");
        }

        return Math.Log(sum) - weightedLog / sum;
    }

    // Seleccion aleatoria ponderada
    private int ChooseWeightedPattern(IReadOnlyList<int> domain, double[] weights)
    {
        double total = 0;

        foreach (int tile in domain)
        {
            total += weights[tile];
        }

        if (total <= 0)
        {
            throw new InvalidOperationException("No existen candidatos con peso positivo.");
        }

        double roll = random.NextDouble() * total;
        int last = -1;

        foreach (int tile in domain)
        {
            if (weights[tile] <= 0)
            {
                continue;
            }

            last = tile;
            roll -= weights[tile];

            if (roll < 0)
            {
                return tile;
            }
        }

        return last;
    }

    private void Collapse(Vector2Int cell, int chosen)
    {
        domains[cell.x, cell.y].Clear();
        domains[cell.x, cell.y].Add(chosen);

        Observations++;

        EnqueueOutgoing(cell.x, cell.y);
        Phase = PendingArcs > 0 ? WFCPhase.Propagating : WFCPhase.ReadyToObserve;
        Status = $"Observar ({cell.x},{cell.y}): {tileSet.Tiles[chosen].id}.";

        CheckCompletion();
    }

    // ========================================================
    // PROPAGACION (sin cambios del Lab 8)
    // ========================================================
    private bool Propagate()
    {
        if (Phase != WFCPhase.Propagating)
        {
            return false;
        }

        while (pendingArcs.Count > 0)
        {
            WFCArc arc = pendingArcs.Dequeue();

            int nx = arc.x + TileSet.Offsets[arc.direction].x;
            int ny = arc.y + TileSet.Offsets[arc.direction].y;

            List<int> source = domains[arc.x, arc.y];
            List<int> target = domains[nx, ny];
            int before = target.Count;

            for (int i = target.Count - 1; i >= 0; i--)
            {
                bool supported = false;

                foreach (int origin in source)
                {
                    if (compatible[arc.direction, origin, target[i]])
                    {
                        supported = true;
                        break;
                    }
                }

                if (!supported)
                {
                    target.RemoveAt(i);
                }
            }

            PropagatedArcs++;

            if (target.Count == before)
            {
                continue;
            }

            if (target.Count == 0)
            {
                ReportContradiction(nx, ny);
                return true;
            }

            EnqueueOutgoing(nx, ny);
            Status = $"Propagar ({nx},{ny}): {before} -> {target.Count} candidatos.";
            return true;
        }

        Phase = WFCPhase.ReadyToObserve;
        Status = "Propagacion terminada. Siguiente: observar.";
        CheckCompletion();
        return true;
    }

    // ========================================================
    // TODO 2: SOLO ARCOS QUE APUNTEN A CELDAS EDITABLES
    // ========================================================
    /*
     * OBJETIVO:
     * Un arco (x,y,d) solo puede achicar el dominio del VECINO,
     * nunca el del origen. Encolar solo los arcos cuyo vecino
     * (destino) sea editable; el origen puede ser fijo o editable.
     */
    private void EnqueueOutgoing(int x, int y)
    {
        for (int d = 0; d < Connections; d++)
        {
            int nx = x + TileSet.Offsets[d].x;
            int ny = y + TileSet.Offsets[d].y;

            if (IsInBounds(nx, ny) && editable[nx, ny])
            {
                pendingArcs.Enqueue(new WFCArc(x, y, d));
            }
        }
    }

    private void ReportContradiction(int x, int y)
    {
        Phase = WFCPhase.Contradiction;
        Contradictions++;
        Status = $"Contradiccion en ({x},{y}). Siguiente: backtracking.";
    }

    private void CheckCompletion()
    {
        if (!IsInitialized || Phase == WFCPhase.Contradiction || PendingArcs > 0)
        {
            return;
        }

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                if (domains[x, y].Count != 1)
                {
                    return;
                }
            }
        }

        Phase = WFCPhase.Completed;
        Status = "Generacion completada.";
    }

    // ========================================================
    // BACKTRACKING (sin cambios del Lab 8)
    // ========================================================
    private List<int>[,] CopyDomains(List<int>[,] source)
    {
        var copy = new List<int>[width, height];

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                copy[x, y] = new List<int>(source[x, y]);
            }
        }

        return copy;
    }

    private void Backtrack()
    {
        // Las relaciones pendientes de la propagacion que llevo a la
        // contradiccion ya no tienen sentido: vamos a restaurar un
        // estado anterior, asi que se descartan.
        pendingArcs.Clear();

        // Vamos "deshaciendo" decisiones (la mas reciente primero, por
        // ser una pila) hasta encontrar una que todavia tenga alguna
        // alternativa sin probar, o hasta quedarnos sin decisiones.
        while (decisions.Count != 0)
        {
            // Limite de seguridad: si ya se intentaron demasiados
            // retrocesos, nos rendimos en vez de seguir indefinidamente.
            if (Backtracks >= maxBacktracks)
            {
                Phase = WFCPhase.Failed;
                Status = "Backtracks es mayor a max backtracks";
                return;
            }

            Backtracks++;
            var ultimaDecision = decisions.Pop();

            // Esta decision ya probo todas sus alternativas antes (en
            // un retroceso previo): no queda nada mas que intentar aca,
            // asi que seguimos retrocediendo hacia la decision anterior
            // (la siguiente en la pila), sin salir del while.
            if (ultimaDecision.remaining.Count == 0)
            {
                continue;
            }

            // Restauramos los dominios EXACTAMENTE como estaban antes de
            // esa decision. Usamos CopyDomains (una copia nueva e
            // independiente) en vez de asignar el snapshot directamente,
            // porque Collapse() y Propagate() modifican las listas de
            // "domains" en el lugar -- si "domains" fuera el mismo
            // objeto que el snapshot, lo corromperiamos apenas sigamos
            // generando, y perderiamos la posibilidad de restaurar este
            // mismo punto otra vez mas adelante si hiciera falta.
            domains = CopyDomains(ultimaDecision.snapshot);

            // Probamos una alternativa que todavia no se uso para esta
            // celda, y la sacamos de la lista de pendientes para no
            // repetirla si hace falta retroceder sobre esta misma
            // decision de nuevo.
            var nuevoPatron = ultimaDecision.remaining[0];
            ultimaDecision.remaining.Remove(nuevoPatron);

            // Volvemos a apilar la MISMA decision (con su lista de
            // alternativas ya mas chica), por si esta nueva eleccion
            // tambien termina en contradiccion mas adelante.
            decisions.Push(ultimaDecision);

            // Collapse() ya se encarga de fijar el nuevo patron, encolar
            // los arcos salientes y dejar la fase lista para que
            // Step() siga generando con normalidad.
            Collapse(ultimaDecision.cell, nuevoPatron);
            return;
        }

        // Se vacio toda la pila de decisiones sin encontrar ninguna
        // alternativa disponible. Si la contradiccion aparecio antes de
        // la primera observacion, el contexto fijo alrededor de la
        // region es incompatible con todo lo aprendido.
        Phase = WFCPhase.Failed;
        Status = "Sin alternativas: las restricciones alrededor de la region impiden generarla.";
    }

    private void Step()
    {
        switch (Phase)
        {
            case WFCPhase.ReadyToObserve:
                Observe();
                break;

            case WFCPhase.Propagating:
                Propagate();
                break;

            case WFCPhase.Contradiction:
                Backtrack();
                break;
        }
    }

    private void Clear()
    {
        domains = null;
        compatible = null;
        pendingArcs.Clear();
        decisions.Clear();
        Phase = WFCPhase.NotInitialized;
    }

    public bool IsInBounds(int x, int y)
    {
        return x >= 0 && y >= 0 && x < width && y < height;
    }

    public int GetResolvedTile(int x, int y)
    {
        return IsInitialized && IsInBounds(x, y) && domains[x, y].Count == 1 ? domains[x, y][0] : -1;
    }
}

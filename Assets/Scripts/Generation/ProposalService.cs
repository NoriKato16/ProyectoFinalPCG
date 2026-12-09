using System;
using System.Collections.Generic;
using System.Linq;
using Laboratorios.Lab10.WaveFunctionCollapse;

/*
 * ========================================================
 * PROPUESTAS DEL ASISTENTE
 * ========================================================
 *
 * El asistente no escribe directamente en el mapa del diseñador: genera varias
 * ALTERNATIVAS sobre copias del mapa, las puntua con las heuristicas y las
 * ordena. El diseñador mira, elige una y recien ahi se aplica (Aceptar), o las
 * descarta y el mapa queda intacto (Rechazar).
 *
 * Flujo de Generate:
 *   1. Copiar el mapa (Clone) una vez por alternativa.
 *   2. Generar la region sobre cada copia, con una semilla distinta.
 *   3. Evaluar cada resultado COMPLETO (no solo la region generada), porque
 *      por ejemplo la conectividad es una propiedad de todo el mapa.
 *   4. Normalizar y ordenar por puntaje (MapEvaluator.Rank).
 */

// Una alternativa: el mapa completo ya generado, su puntaje y la semilla que la produjo.
public class Proposal
{
    public MapGrid grid;

    // Solo en propuestas de salas: la grilla de salas resultante (grid es la de tiles ya expandida).
    public MapGrid macro;

    public MapScore score;
    public int seed;
    public GenerationResult result;
}

// Todas las alternativas de una misma peticion, ordenadas de mayor a menor puntaje.
public class ProposalSet
{
    public List<Proposal> alternatives = new List<Proposal>();

    // Cuantas alternativas fallaron al generarse y el motivo de la ultima.
    public int failures;
    public string failureMessage;

    public bool Any => alternatives.Count > 0;
    public Proposal Recommended => alternatives.Count > 0 ? alternatives[0] : null;
}

public static class ProposalService
{
    public const int MaxAlternatives = 8;

    // Si las primeras alternativas fallan una tras otra, lo mas probable es que la region sea
    // imposible con el contexto pintado: no tiene sentido seguir intentando (cada intento puede tardar).
    private const int MaxConsecutiveFailures = 2;

    public static ProposalSet Generate(MapGrid baseGrid, bool[,] editableMask, TileSet tileSet,
        IRegionGenerator generator, int count, int baseSeed, HeuristicWeights weights)
    {
        var set = new ProposalSet();
        count = Math.Max(1, Math.Min(count, MaxAlternatives));
        int consecutiveFailures = 0;

        for (int i = 0; i < count; i++)
        {
            int seed = unchecked(baseSeed + i);
            var copy = baseGrid.Clone();
            var result = generator.GenerateRegion(copy, editableMask, tileSet, seed);

            if (!result.Success)
            {
                set.failures++;
                set.failureMessage = result.Message;
                consecutiveFailures++;

                if (!set.Any && consecutiveFailures >= MaxConsecutiveFailures)
                {
                    break;
                }

                continue;
            }

            consecutiveFailures = 0;
            set.alternatives.Add(new Proposal
            {
                grid = copy,
                seed = seed,
                result = result,
                score = MapEvaluator.Evaluate(copy, tileSet)
            });
        }

        Rerank(set, weights);
        return set;
    }

    /*
     * Propuestas por salas: el generador (WFC o Markov) trabaja sobre la grilla de SALAS, el resultado se
     * expande a tiles con RoomExpander y es ESE mapa de tiles el que se puntua con las heuristicas, porque
     * la conectividad que importa es la real (por las aberturas y puertas de cada bloque).
     */
    public class LayoutRequest
    {
        public MapGrid fine;
        public MapGrid macro;
        public TileSet fineTiles;
        public TileSet macroTiles;
        public bool[,] solveMask;
        public bool[,] applyMask;
        public int mapSeed;
    }

    public static ProposalSet GenerateLayouts(LayoutRequest request, IRegionGenerator generator, int count, int baseSeed, HeuristicWeights weights)
    {
        var set = new ProposalSet();

        if (!RoomExpander.FineTiles.TryResolve(request.fineTiles, out var plantillas, out string error))
        {
            set.failureMessage = error;
            return set;
        }

        count = Math.Max(1, Math.Min(count, MaxAlternatives));
        int consecutiveFailures = 0;

        for (int i = 0; i < count; i++)
        {
            int seed = unchecked(baseSeed + i);
            var borrador = request.macro.Clone();
            var result = generator.GenerateRegion(borrador, request.solveMask, request.macroTiles, seed);

            if (!result.Success)
            {
                set.failures++;
                set.failureMessage = result.Message;
                consecutiveFailures++;

                if (!set.Any && consecutiveFailures >= MaxConsecutiveFailures)
                {
                    break;
                }

                continue;
            }

            consecutiveFailures = 0;

            // Del borrador solo se conserva lo que el asistente puede cambiar; lo demas queda como estaba.
            var macroFinal = request.macro.Clone();
            for (int x = 0; x < macroFinal.Width; x++)
            {
                for (int y = 0; y < macroFinal.Height; y++)
                {
                    if (request.applyMask[x, y])
                    {
                        macroFinal.SetTiles(x, y, borrador.GetTiles(x, y));
                    }
                }
            }

            var fineFinal = request.fine.Clone();
            RoomExpander.RewriteBlocks(fineFinal, request.macro, macroFinal, request.applyMask, request.macroTiles, plantillas, request.mapSeed);

            set.alternatives.Add(new Proposal
            {
                grid = fineFinal,
                macro = macroFinal,
                seed = seed,
                result = result,
                score = MapEvaluator.Evaluate(fineFinal, request.fineTiles)
            });
        }

        Rerank(set, weights);
        return set;
    }

    // Recalcula los puntajes y el orden con otros pesos, sin volver a generar nada.
    public static void Rerank(ProposalSet set, HeuristicWeights weights)
    {
        MapEvaluator.Rank(set.alternatives.Select(p => p.score).ToList(), weights);
        set.alternatives = set.alternatives.OrderByDescending(p => p.score.total).ToList();
    }
}

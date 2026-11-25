using System.Collections.Generic;
using Laboratorios.Lab10.WaveFunctionCollapse;
using System.Linq;

/*
 * ========================================================
 * PUNTAJE COMBINADO DE UN GRUPO DE ALTERNATIVAS
 * ========================================================
 *
 * Las tres heuristicas (Conectividad, Cobertura, Limpieza) devuelven valores
 * crudos con rangos muy distintos: en mapas generados con WFC la Limpieza
 * queda siempre entre 0,94 y 0,97, mientras que la Conectividad va de 0,04 a 0,27.
 * Si se sumaran tal cual, la Limpieza no ayudaria a decidir nada.
 *
 * Por eso, para comparar N alternativas de una misma propuesta, cada heuristica
 * se NORMALIZA entre ellas: la mejor alternativa en ese criterio vale 1, la
 * peor vale 0 y las demas quedan en proporcion.
 *
 * EJEMPLO con tres alternativas (Limpieza cruda 0,95 / 0,96 / 0,97):
 *   normalizada = (valor - minimo) / (maximo - minimo)
 *   0,95 -> 0     0,96 -> 0,5     0,97 -> 1
 *
 * Si todas las alternativas valen lo mismo en un criterio (maximo == minimo),
 * ese criterio no distingue nada: todas reciben 0,5 (neutro).
 */
public static class MapEvaluator
{
    // ========================================================
    // TODO 1: EVALUAR UN MAPA
    // ========================================================
    /*
     * OBJETIVO:
     * Calcular las tres heuristicas de un mapa y guardarlas en un MapScore.
     * "total" se deja en 0: lo calcula Rank.
     */
    public static MapScore Evaluate(MapGrid grid, TileSet tileSet)
    {
        return new MapScore
        {
            connectivity = Heuristics.Connectivity(grid, tileSet),
            coverage = Heuristics.Coverage(grid, tileSet),
            cleanliness = Heuristics.Cleanliness(grid)
        };
    }

    // ========================================================
    // TODO 2: NORMALIZAR UN VALOR
    // ========================================================
    /*
     * OBJETIVO:
     * Llevar "valor" al rango 0..1 segun el minimo y el maximo del grupo.
     *
     * Cuidado: si maximo y minimo son (casi) iguales, la division seria por
     * cero. En ese caso devolver 0,5.
     */
    private static float Normalize(float value, float min, float max)
    {
        if (max - min < 0.0001f)
        {
            return 0.5f;
        }

        return (value - min) / (max - min);
    }

    // ========================================================
    // TODO 3: PUNTAJE FINAL DE CADA ALTERNATIVA
    // ========================================================
    /*
     * OBJETIVO:
     * Completar el campo "total" (0 a 100) de cada MapScore de la lista.
     *
     * Pasos:
     *  1. Buscar el minimo y el maximo de cada heuristica en toda la lista.
     *  2. Para cada alternativa, normalizar sus tres valores con Normalize.
     *  3. total = 100 * (suma de peso * valor normalizado) / (suma de pesos).
     *
     * Cuidados:
     *  - Si la lista esta vacia, no hacer nada.
     *  - Si la suma de pesos es 0, dejar todos los totales en 0 (no dividir por cero).
     */
    public static void Rank(List<MapScore> scores, HeuristicWeights weights)
    {
        if (scores.Count == 0)
        {
            return;
        }

        float sumaPesos = weights.connectivity + weights.coverage + weights.cleanliness;

        if (sumaPesos <= 0f)
        {
            foreach (var s in scores)
            {
                s.total = 0;
            }
            return;
        }

        float minCon = scores.Min(s => s.connectivity);
        float maxCon = scores.Max(s => s.connectivity);
        float minCob = scores.Min(s => s.coverage); 
        float maxCob = scores.Max(s => s.coverage);
        float minLim = scores.Min(s => s.cleanliness);
        float maxLim = scores.Max(s => s.cleanliness);

        foreach (var s in scores)
        {
            float nCon = Normalize(s.connectivity, minCon, maxCon);
            float nCob = Normalize(s.coverage, minCob, maxCob);
            float nLim = Normalize(s.cleanliness, minLim, maxLim);

            float suma = weights.connectivity * nCon + weights.coverage * nCob + weights.cleanliness * nLim;
            s.total = 100f * suma / sumaPesos;
        }
    }
}

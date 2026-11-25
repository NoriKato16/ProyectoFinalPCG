using System;

/*
 * Resultado de evaluar un mapa.
 *
 * Los tres valores "crudos" (0 a 1) los calcula MapEvaluator.Evaluate para un
 * mapa suelto. El "total" (0 a 100) lo calcula MapEvaluator.Rank, porque
 * depende de las otras alternativas con las que se compara.
 */
[Serializable]
public class MapScore
{
    public float connectivity;
    public float coverage;
    public float cleanliness;

    // Puntaje final entre 0 y 100, solo tiene sentido dentro de un grupo de alternativas.
    public float total;
}

/*
 * Cuanto pesa cada heuristica en el puntaje final.
 * No hace falta que sumen 1: Rank divide por la suma de los tres.
 * Mas adelante el diseñador los edita desde el panel Asistido.
 */
[Serializable]
public class HeuristicWeights
{
    public float connectivity = 0.4f;
    public float coverage = 0.4f;
    public float cleanliness = 0.2f;
}

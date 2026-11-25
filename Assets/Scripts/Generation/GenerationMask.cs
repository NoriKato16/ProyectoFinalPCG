using UnityEngine;

/*
 * ========================================================
 * QUE CELDAS PUEDE TOCAR EL ASISTENTE
 * ========================================================
 *
 * El generador recibe una mascara: true = "esta celda se genera", false = "esta celda es
 * contexto fijo y no se toca". Aqui se decide esa mascara a partir de lo que el diseñador
 * hizo en el mapa:
 *
 *   se genera  =  (celda vacia  O  celda dentro de la region elegida)  Y  NO protegida
 *
 * - Las celdas VACIAS siempre se generan (el generador exige que todo lo que no se genera
 *   tenga un tile, asi que una celda vacia no puede quedar como contexto).
 * - La REGION es un rectangulo que el diseñador elige para pedir "rehaz esto": sus celdas se
 *   regeneran aunque ya tengan un tile.
 * - Las celdas PROTEGIDAS (locked) ya pintadas nunca se generan, ni siquiera dentro de la region:
 *   quedan como contexto fijo que el asistente tiene que respetar.
 */
public static class GenerationMask
{
    // La region se define por dos esquinas opuestas, en cualquier orden.
    public static bool RegionContains(Vector2Int cornerA, Vector2Int cornerB, int x, int y)
    {
        return x >= Mathf.Min(cornerA.x, cornerB.x) && x <= Mathf.Max(cornerA.x, cornerB.x)
            && y >= Mathf.Min(cornerA.y, cornerB.y) && y <= Mathf.Max(cornerA.y, cornerB.y);
    }

    /*
     * Mascaras para generar sobre la grilla de SALAS (lo que usa el asistente):
     *
     *   apply : las salas que el asistente va a CAMBIAR.
     *           - Con una region elegida: todas las salas de esa region (aunque ya tengan un tipo).
     *           - Sin region: solo las salas vacias.
     *           En ambos casos se excluyen las salas protegidas que ya tienen un tipo.
     *   solve : apply mas las salas vacias de afuera. El generador exige que lo que no se genera tenga
     *           un tipo, asi que las vacias participan del calculo, pero su resultado se descarta
     *           (solo se aplica "apply"). Asi se puede generar una region y dejar el resto en blanco.
     */
    public static void BuildMacro(MapGrid macro, int regionId, out bool[,] solve, out bool[,] apply, out int count)
    {
        solve = new bool[macro.Width, macro.Height];
        apply = new bool[macro.Width, macro.Height];
        count = 0;

        for (int x = 0; x < macro.Width; x++)
        {
            for (int y = 0; y < macro.Height; y++)
            {
                bool vacia = macro.GetTiles(x, y) == MapGrid.Vacio;
                bool protegida = macro.IsBlocked(x, y) && !vacia;
                bool enObjetivo = regionId > 0 ? macro.GetRegion(x, y) == regionId : vacia;

                if (enObjetivo && !protegida)
                {
                    apply[x, y] = true;
                    count++;
                }

                if ((enObjetivo || vacia) && !protegida)
                {
                    solve[x, y] = true;
                }
            }
        }
    }

    public static bool[,] Build(MapGrid grid, bool hasRegion, Vector2Int cornerA, Vector2Int cornerB, out int count)
    {
        var mask = new bool[grid.Width, grid.Height];
        count = 0;

        for (int x = 0; x < grid.Width; x++)
        {
            for (int y = 0; y < grid.Height; y++)
            {
                bool vacia = grid.GetTiles(x, y) == MapGrid.Vacio;
                bool enRegion = hasRegion && RegionContains(cornerA, cornerB, x, y);

                // Proteger una celda vacia no tiene efecto: no hay nada que conservar.
                bool protegida = grid.IsBlocked(x, y) && !vacia;

                if ((vacia || enRegion) && !protegida)
                {
                    mask[x, y] = true;
                    count++;
                }
            }
        }

        return mask;
    }
}

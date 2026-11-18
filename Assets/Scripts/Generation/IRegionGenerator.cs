using Laboratorios.Lab10.WaveFunctionCollapse;

// Contrato comun de WFC y Markov: la ventana y ProposalService los usan sin saber cual es.
public interface IRegionGenerator
{
    // editableMask[x,y] = true  -> la celda se regenera.
    // editableMask[x,y] = false -> contexto fijo: se lee pero nunca se modifica.
    // Escribe en grid solo si la generacion tuvo exito. La mascara es temporal
    // (no se guarda en la escena), por eso puede ser bool[,].
    GenerationResult GenerateRegion(MapGrid grid, bool[,] editableMask, TileSet tileSet, int seed);
}

public class GenerationResult
{
    public bool Success;
    public string Message;
    public int Observations;
    public int Backtracks;
    public int Contradictions;
}


using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Laboratorios.Lab10.WaveFunctionCollapse
{
    [Serializable]
    public struct RockCaveSprites
    {
        [Tooltip("La losa oscura del recorte mira hacia arriba.")]
        public Sprite unLado;
        [Tooltip("Contactos arriba y a la derecha.")]
        public Sprite esquina;
        [Tooltip("Contactos arriba y abajo.")]
        public Sprite opuestos;
        [Tooltip("Contactos arriba, a la derecha y abajo.")]
        public Sprite tresLados;
        public Sprite cuatroLados;
    }

    /*
     * ========================================================
     * LABORATORIO 8 - WFC II: APRENDIZAJE DESDE UNA MATRIZ
     * ========================================================
     *
     * OBJETIVO:
     * Aprender que patrones aparecen en un ejemplo, con que
     * frecuencia y que relaciones mantienen con sus vecinos.
     *
     * La entrada es un TXT/CSV de simbolos de terreno:
     *
     *   P,P,P,R,R
     *   P,P,R,A,R
     *   B,P,P,R,R
     *
     * MODELO DE DATOS:
     *   Sample[x,y]     -> indice del tile en esa posicion.
     *   Frequencies[t] -> apariciones globales del tile t.
     *   Counts[d,a,b]  -> veces que b aparece en direccion d de a.
     *   Weights[d,a,b] -> probabilidad condicional aprendida.
     *
     * DIRECCIONES:
     *   Cardinal: N, E, S, W.
     *   Moore:    anteriores + NE, SE, SW, NW.
     *
     * Las direcciones tienen un orden compartido con WFCGenerator.
     * Se entrega resuelta la estructura de datos, el flujo Learn(),
     * las consultas de estadisticas y las validaciones de entrada.
     * Los bloques TODO contienen las etapas a desarrollar.
     */

    [CreateAssetMenu(fileName = "TileSet", menuName = "PCG/TileSet")]
    public class TileSet : ScriptableObject
    {
        public string id = "Terreno";

        [SerializeField]
        private List<WFCTile> tiles = new List<WFCTile>
        {
            // El orden define el indice de cada tile y debe coincidir con la paleta de la ventana:
            // 0 = Cielo, 1 = Hierba, 2 = Roca, 3 = Caverna, 4 = Agua, 5 = Plataforma, 6 = Puerta.
            new WFCTile { id = "C", nombre = "Cielo",      color = new Color32(0x3B, 0x6A, 0x99, 255), transitable = false, colision = TipoColision.Ninguna },
            new WFCTile { id = "H", nombre = "Hierba",     color = new Color32(0x4E, 0x8A, 0x45, 255), transitable = true,  colision = TipoColision.Solida },
            new WFCTile { id = "R", nombre = "Roca",       color = new Color32(0x76, 0x56, 0x3A, 255), transitable = false, colision = TipoColision.Solida },
            new WFCTile { id = "V", nombre = "Caverna",    color = new Color32(0x3A, 0x28, 0x1C, 255), transitable = true,  colision = TipoColision.Ninguna },
            new WFCTile { id = "A", nombre = "Agua",       color = new Color32(0x6F, 0xA8, 0xC7, 255), transitable = false, colision = TipoColision.Ninguna },
            new WFCTile { id = "P", nombre = "Plataforma", color = new Color32(0xC9, 0x9B, 0x3B, 255), transitable = true,  colision = TipoColision.Plataforma },
            new WFCTile { id = "D", nombre = "Puerta",     color = new Color32(0x8E, 0x5B, 0xD0, 255), transitable = true,  colision = TipoColision.Puerta }
        };
        [SerializeField] private TextAsset matrizEntrenamiento;
        [SerializeField] private RockCaveSprites bordesRocaCaverna;

        private void OnEnable()
        {
            Aprender();
        }

        // Se llama al cambiar algo en el Inspector (ej. arrastrar otra matriz) para reaprender al instante.
        private void OnValidate()
        {
            Aprender();
        }

        // Una matriz invalida no debe lanzar excepciones en cada recarga del editor: se avisa y se sigue.
        private void Aprender()
        {
            if (matrizEntrenamiento == null)
            {
                return;
            }

            try
            {
                Learn(matrizEntrenamiento.text);
            }
            catch (FormatException ex)
            {
                Debug.LogWarning("TileSet '" + name + "': " + ex.Message);
            }
        }

        public IReadOnlyList<WFCTile> Tiles => tiles;
        public RockCaveSprites BordesRocaCaverna => bordesRocaCaverna;
        public int[,] Sample { get; private set; }
        public int[] Frequencies { get; private set; }
        public int[,,] Counts { get; private set; }
        public double[,,] Weights { get; private set; }

        public int Width => Sample == null ? 0 : Sample.GetLength(0);
        public int Height => Sample == null ? 0 : Sample.GetLength(1);
        public bool HasSample => Sample != null;

        public static readonly Vector2Int[] Offsets =
        {
            new Vector2Int(0, 1),
            new Vector2Int(1, 0),
            new Vector2Int(0, -1),
            new Vector2Int(-1, 0),
            new Vector2Int(1, 1),
            new Vector2Int(1, -1),
            new Vector2Int(-1, -1),
            new Vector2Int(-1, 1)
        };

        public static readonly string[] Directions = { "N", "E", "S", "W", "NE", "SE", "SW", "NW" };

        public static int Opposite(int direction)
        {
            return direction < 4 ? (direction + 2) % 4 : 4 + (direction - 4 + 2) % 4;
        }

        public void Learn(string text)
        {
            int[,] matrix = LoadMatrix(text);
            int[] frequencies = CountFrequencies(matrix);
            int[,,] counts = CountNeighbors(matrix);
            double[,,] probabilities = CalculateProbabilities(counts);

            Sample = matrix;
            Frequencies = frequencies;
            Counts = counts;
            Weights = probabilities;
        }

        // ========================================================
        // ETAPA 1: CARGAR LA MATRIZ DE ENTRENAMIENTO
        // ========================================================
        /*
         * OBJETIVO:
         * Interpretar el ejemplo textual como una matriz de indices.
         *
         * Las filas del TXT/CSV se leen desde arriba hacia abajo;
         * en Unity, la coordenada Y del mapa crece hacia arriba.
         * La conversion debe respetar ese cambio de orientacion.
         *
         * Se proporciona el lector de filas, la validacion del
         * formato y la asociacion simbolo-indice.
         */
        private int[,] LoadMatrix(string text)
        {
            var symbols = new Dictionary<string, int>();

            for (int t = 0; t < tiles.Count; t++)
            {
                string symbol = tiles[t]?.id;

                if (string.IsNullOrEmpty(symbol) || symbol.Length != 1 || symbols.ContainsKey(symbol))
                {
                    throw new FormatException("Cada tile requiere un ID unico de un caracter.");
                }

                symbols.Add(symbol, t);
            }

            if (symbols.Count == 0)
            {
                throw new FormatException("No hay tiles configurados.");
            }

            var rows = new List<string[]>();
            string[] lines = (text ?? "").TrimStart('﻿').Replace("\r", "").Split('\n');

            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                string[] tokens;

                if (line.Contains(",") || line.Contains(";"))
                {
                    tokens = line.Split(new[] { ',', ';' });
                }
                else if (line.IndexOfAny(new[] { ' ', '\t' }) >= 0)
                {
                    tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                }
                else
                {
                    tokens = SplitCharacters(line);
                }

                if (tokens.Length == 0 || (rows.Count > 0 && tokens.Length != rows[0].Length))
                {
                    throw new FormatException("La matriz debe ser rectangular.");
                }

                for (int x = 0; x < tokens.Length; x++)
                {
                    tokens[x] = tokens[x].Trim();

                    if (!symbols.ContainsKey(tokens[x]))
                    {
                        throw new FormatException("Tile desconocido: " + tokens[x]);
                    }
                }

                rows.Add(tokens);
            }

            if (rows.Count == 0 || rows[0].Length == 0)
            {
                throw new FormatException("La matriz esta vacia.");
            }

            if ((long)rows.Count * rows[0].Length > 4096)
            {
                throw new FormatException("Maximo 4096 celdas.");
            }

            int width = rows[0].Length;
            int height = rows.Count;
            var matrix = new int[width, height];

            // Recorremos "rows" tal como vino del texto: i = fila (0 = la
            // linea de mas arriba del archivo), j = columna. Por cada
            // simbolo validado, lo traducimos a su indice de tile y lo
            // guardamos en la posicion que le corresponde dentro de "matrix".
            for (int i = 0; i < height; i++)
            {
                string symbol;
                for (int j = 0; j < width; j++)
                {
                    symbol = rows[i][j];
                    int indiceTile = symbols[symbol]; // traduce el simbolo (ej. "P") a su indice de tile

                    // x no necesita ninguna transformacion: las columnas van
                    // en el mismo orden en el texto que en Unity (izquierda
                    // a derecha en ambos).
                    int x = j;

                    // y SI necesita invertirse: el texto se lee de arriba
                    // hacia abajo (i=0 es la linea de arriba), pero en Unity
                    // la coordenada Y crece hacia arriba. Por eso la primera
                    // fila del texto (i=0) tiene que terminar en el "y" mas
                    // alto (height-1), y la ultima fila (i=height-1) en y=0.
                    int y = height - 1 - i;

                    matrix[x, y] = indiceTile;
                }
            }
            return matrix;
        }

        // ========================================================
        // ETAPA 2: FRECUENCIAS GLOBALES
        // ========================================================
        /*
         * OBJETIVO:
         * Contar la presencia de cada tipo de terreno en Sample.
         *
         * EJEMPLO:
         * Una muestra con 12 celdas puede contener 5 P, 4 R,
         * 2 A y 1 B. El conteo es diferente de la probabilidad:
         * esta ultima se obtiene considerando el total de celdas.
         */
        private int[] CountFrequencies(int[,] matrix)
        {
            var frequencies = new int[tiles.Count];
            int width = matrix.GetLength(0);
            int height = matrix.GetLength(1);

            // Recorremos cada celda de la matriz de entrenamiento y le
            // sumamos 1 al contador del tile que aparece ahi. Al final,
            // frequencies[t] es f(t) de la formula del enunciado: la
            // cantidad total de apariciones de ese tile en la muestra.
            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < height; j++)
                {
                    int indiceTile = matrix[i, j];
                    frequencies[indiceTile] += 1;
                }
            }

            return frequencies;
        }

        // ========================================================
        // ETAPA 3: APRENDIZAJE DE RELACIONES LOCALES
        // ========================================================
        /*
         * OBJETIVO:
         * Reconocer que tiles pueden aparecer en cada direccion
         * respecto de un tile de origen.
         *
         * EJEMPLO CONCEPTUAL:
         * Un lago puede contener muchos pares Agua-Agua, mientras
         * su borde presenta pares Agua-Arena. El orden y la
         * direccion de la pareja importan.
         *
         * Primero analizar las cuatro direcciones cardinales.
         * Despues extender el aprendizaje a las cuatro diagonales.
         * Evitar interpretar celdas exteriores como vecinos reales.
         */
        private int[,,] CountNeighbors(int[,] matrix)
        {
            int width = matrix.GetLength(0);
            int height = matrix.GetLength(1);
            var counts = new int[8, tiles.Count, tiles.Count];

            // Por cada celda (i,j) de la matriz miramos sus 8 vecinos
            // posibles (las 4 direcciones cardinales mas las 4 diagonales,
            // en el orden de "Offsets") y registramos: "el tile que hay en
            // (i,j), en la direccion k, tuvo a este otro tile como vecino".
            // counts[k, origen, vecino] acumula cuantas veces se observo esa
            // combinacion en toda la muestra.
            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < height; j++)
                {
                    int origen = matrix[i, j];

                    for (int k = 0; k < 8; k++)
                    {
                        int vecinoX = i + Offsets[k].x;
                        int vecinoY = j + Offsets[k].y;

                        // Si el vecino calculado cae fuera de la matriz
                        // (porque (i,j) esta en un borde), simplemente no se
                        // cuenta: no existe un vecino real ahi.
                        if (vecinoX >= 0 && vecinoX < width)
                        {
                            if (vecinoY >= 0 && vecinoY < height)
                            {
                                int vecino = matrix[vecinoX, vecinoY];
                                counts[k, origen, vecino] += 1;
                            }

                        }
                    }
                }
            }

            return counts;
        }

        // ========================================================
        // ETAPA 4: PROBABILIDADES CONDICIONALES
        // ========================================================
        /*
         * OBJETIVO:
         * Transformar las frecuencias de las relaciones aprendidas
         * en probabilidades segun el origen y la direccion.
         *
         * EJEMPLO:
         * Si al Este de P se observaron 3 veces R y 1 vez B,
         * la proporcion de R es mayor que la de B en ese contexto.
         * Esto no determina la frecuencia global de R ni de B.
         */
        private double[,,] CalculateProbabilities(int[,,] counts)
        {
            var probabilities = new double[8, tiles.Count, tiles.Count];

            // Para cada direccion (i) y cada tile de origen (j), normalizamos
            // los conteos aprendidos en counts[i,j,*] para convertirlos en
            // una distribucion de probabilidad:
            //   P(b | a=j, d=i) = counts[i,j,b] / (suma de counts[i,j,*])
            for (int i = 0; i < 8; i++)
            {
                for (int j = 0; j < tiles.Count; j++)
                {
                    // total = cuantas veces, en toda la muestra, se observo
                    // CUALQUIER vecino del tile j en la direccion i -- es el
                    // denominador de la formula de arriba.
                    float total = 0;
                    for (int k = 0; k < tiles.Count; k++)
                    {
                       total += counts[i, j, k];

                    }

                    // Si nunca se observo esa combinacion direccion+origen,
                    // no hay nada que normalizar: probabilities[i,j,*] se
                    // queda en 0 (su valor por defecto), indicando "sin
                    // evidencia en el entrenamiento" para ese contexto.
                    if (total > 0)
                    {
                        for (int b = 0; b < tiles.Count; b++)
                        {
                            probabilities[i, j, b] = counts[i, j, b] / total;
                        }
                    }
                }
            }

            return probabilities;
        }

        public double Global(int tile)
        {
            return HasSample ? (double)Frequencies[tile] / Sample.Length : 0;
        }

        // Tiles que se pueden generar: habilitados y observados en el entrenamiento.
        // WFC y Markov usan este mismo conjunto para que la comparacion sea justa.
        public List<int> CandidatosDisponibles()
        {
            var disponibles = new List<int>();

            if (!HasSample)
            {
                return disponibles;
            }

            for (int t = 0; t < tiles.Count; t++)
            {
                if (tiles[t].available && Frequencies[t] > 0)
                {
                    disponibles.Add(t);
                }
            }

            return disponibles;
        }

        public int Total(int direction, int tile)
        {
            int total = 0;

            for (int b = 0; b < tiles.Count; b++)
            {
                total += Counts[direction, tile, b];
            }

            return total;
        }

        public string StatisticsCsv()
        {
            var csv = new StringBuilder();
            csv.AppendLine("tipo,direccion,origen,vecino,frecuencia,probabilidad");

            for (int a = 0; a < tiles.Count; a++)
            {
                string probability = Global(a).ToString("R", CultureInfo.InvariantCulture);
                csv.AppendLine($"global,,{tiles[a].id},,{Frequencies[a]},{probability}");

                for (int d = 0; d < 8; d++)
                {
                    for (int b = 0; b < tiles.Count; b++)
                    {
                        probability = Weights[d, a, b].ToString("R", CultureInfo.InvariantCulture);
                        csv.AppendLine($"par,{Directions[d]},{tiles[a].id},{tiles[b].id},{Counts[d, a, b]},{probability}");
                    }
                }
            }

            return csv.ToString();
        }

        private static string[] SplitCharacters(string text)
        {
            var result = new string[text.Length];

            for (int i = 0; i < text.Length; i++)
            {
                result[i] = text[i].ToString();
            }

            return result;
        }
    }
}

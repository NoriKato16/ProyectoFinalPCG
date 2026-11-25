using System;
using UnityEngine;

namespace Laboratorios.Lab10.WaveFunctionCollapse
{
    /*
     * LABORATORIO 8 - WFC II: PATRONES DE ENTRENAMIENTO
     *
     * Cada tile se identifica mediante un simbolo (por ejemplo P, R, A o B).
     * El prefab representa ese tipo de terreno durante la visualizacion.
     * La propiedad available permite excluirlo de la generacion.
     *
     * A diferencia del laboratorio anterior, aqui NO se configuran
     * manualmente las conexiones entre piezas: se aprenden desde
     * una matriz de ejemplo en TileSet.
     *
     * Este script se entrega completo. No contiene TODO.
     */

    public enum WFCDirection { North, East, South, West, NorthEast, SouthEast, SouthWest, NorthWest }

    // Que fisica 2D tiene el tile al construir el mapa en la escena.
    public enum TipoColision
    {
        Ninguna,     // Se ve pero se atraviesa (cielo, cavernas, agua).
        Solida,      // Bloquea al personaje por todos lados (roca, hierba).
        Plataforma,  // Solo bloquea desde arriba: se puede subir desde abajo (plataformas de un solo sentido).
        Puerta       // Zona disparadora (trigger): no bloquea, avisa cuando el personaje entra.
    }

    [Serializable]
    public class WFCTile
    {
        [Tooltip("Un caracter, igual al utilizado en la matriz de entrenamiento.")]
        public string id;

        [Tooltip("Nombre que ve el usuario en la paleta de la herramienta.")]
        public string nombre;

        [Tooltip("Color del tile en la paleta y en la grilla de la herramienta.")]
        public Color color = Color.gray;

        [Tooltip("Imagen del tile en el mapa construido. Opcional: si falta, se usa un cuadrado del color del tile.")]
        public Sprite sprite;

        [Tooltip("Objeto que se instancia en lugar del sprite al construir. Opcional; si se usa, la colision la define el propio prefab.")]
        public GameObject prefab;
        public bool available = true;

        [Tooltip("Si el jugador puede caminar por este tile. Lo usan las heuristicas de conectividad.")]
        public bool transitable;

        [Tooltip("Fisica 2D al construir el mapa: Ninguna, Solida, Plataforma (un solo sentido) o Puerta (trigger).")]
        public TipoColision colision;
    }
}

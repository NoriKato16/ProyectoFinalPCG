using Laboratorios.Lab10.WaveFunctionCollapse;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

public class MetroidvaniaToolWindow : EditorWindow
{
    private const string UiFolder = "Assets/Editor/UI/";

    [MenuItem("PCG/Herramienta Metroidvania")]
    public static void Open()
    {
        var window = GetWindow<MetroidvaniaToolWindow>();
        window.titleContent = new GUIContent("Metroidvania Tool");
        window.minSize = new Vector2(900, 560);
    }

    private void CreateGUI()
    {
        var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UiFolder + "MetroidvaniaToolWindow.uxml");
        var uss = AssetDatabase.LoadAssetAtPath<StyleSheet>(UiFolder + "MetroidvaniaToolWindow.uss");

        if (uxml == null || uss == null)
        {
            rootVisualElement.Add(new Label("No se encontraron el UXML/USS en " + UiFolder));
            return;
        }

        uxml.CloneTree(rootVisualElement);
        rootVisualElement.styleSheets.Add(uss);

        rootVisualElement.Q<ObjectField>("tileset-field").objectType = typeof(TileSet);
    }
}

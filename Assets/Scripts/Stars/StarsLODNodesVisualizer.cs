using System.Collections.Generic;
using UnityEngine;

public class StarsLODNodesVisualizer : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Stars LOD loader providing desired, loaded, and node metadata.")]
    public StarsLODLoader starsLODLoader;

    [Header("Appearance")]
    [Min(0.001f)]
    public float lineWidth = 0.2f;

    public Material baseMaterial;
    public Color desiredColor = Color.red;
    public Color loadedColor = Color.green;

    private GameObject generatedRoot;
    private Material desiredMaterial;
    private Material loadedMaterial;

    private void Start()
    {
        FindLoader();
    }

    private void FindLoader()
    {
        if (starsLODLoader == null)
            starsLODLoader = FindAnyObjectByType<StarsLODLoader>();
    }

    [ContextMenu("Toggle Bounds")]
    public void ToggleBounds()
    {
        RefreshBounds();
    }

    public void RefreshBounds()
    {
        if (generatedRoot != null)
        {
            ClearGeneratedObjects();
            return;
        }

        FindLoader();

        if (starsLODLoader == null || !starsLODLoader.IsReady)
        {
            Debug.LogWarning(
                "StarsLODNodesVisualizer: StarsLODLoader not found or not ready."
            );
            return;
        }

        BuildBounds();
    }

    private void BuildBounds()
    {
        ClearGeneratedObjects();

        generatedRoot = new GameObject("Generated Stars LOD Bounds");
        CreateMaterials();

        if (desiredMaterial == null || loadedMaterial == null)
        {
            ClearGeneratedObjects();
            return;
        }

        IReadOnlyCollection<uint> desiredNodes = starsLODLoader.DesiredNodeIds;
        IReadOnlyCollection<uint> loadedNodes = starsLODLoader.LoadedNodeIds;

        HashSet<uint> loadedSet = new HashSet<uint>(loadedNodes);

        // Draw every loaded node.
        List<uint> sortedLoadedNodes = new List<uint>(loadedNodes);
        sortedLoadedNodes.Sort();

        int loadedDrawn = 0;

        foreach (uint nodeId in sortedLoadedNodes)
        {
            if (!starsLODLoader.TryGetNodeInfo(
                    nodeId,
                    out StarsLODLoader.StarsLODNodeInfo node))
                continue;

            CreateNodeBounds(node, loadedMaterial, "Loaded");
            loadedDrawn++;
        }

        // Draw every desired node that is not already loaded.
        List<uint> sortedDesiredNodes = new List<uint>(desiredNodes);
        sortedDesiredNodes.Sort();

        int desiredDrawn = 0;

        foreach (uint nodeId in sortedDesiredNodes)
        {
            if (loadedSet.Contains(nodeId))
                continue;

            if (!starsLODLoader.TryGetNodeInfo(
                    nodeId,
                    out StarsLODLoader.StarsLODNodeInfo node))
                continue;

            CreateNodeBounds(node, desiredMaterial, "Desired");
            desiredDrawn++;
        }

        Debug.Log(
            $"StarsLODNodesVisualizer: " +
            $"Layer={starsLODLoader.LayerIndex}, " +
            $"Loaded={loadedDrawn}/{loadedNodes.Count}, " +
            $"Desired={desiredDrawn}/{desiredNodes.Count}"
        );
    }

    private void CreateNodeBounds(
        StarsLODLoader.StarsLODNodeInfo node,
        Material material,
        string stateName)
    {
        if (material == null)
            return;

        GameObject boundsObject = new GameObject(
            $"{stateName} Node {node.nodeId}"
        );

        boundsObject.transform.SetParent(generatedRoot.transform, false);

        LineRenderer line = boundsObject.AddComponent<LineRenderer>();
        line.useWorldSpace = true;

        Vector3 min = node.center - node.halfSize;
        Vector3 max = node.center + node.halfSize;

        Vector3[] corners =
        {
            new Vector3(min.x, min.y, min.z),
            new Vector3(max.x, min.y, min.z),
            new Vector3(max.x, max.y, min.z),
            new Vector3(min.x, max.y, min.z),

            new Vector3(min.x, min.y, max.z),
            new Vector3(max.x, min.y, max.z),
            new Vector3(max.x, max.y, max.z),
            new Vector3(min.x, max.y, max.z)
        };

        Vector3[] path =
        {
            corners[0], corners[1], corners[2], corners[3], corners[0],
            corners[4],
            corners[5], corners[6], corners[7], corners[4],
            corners[0], corners[1], corners[5], corners[6],
            corners[2], corners[3], corners[7]
        };

        line.positionCount = path.Length;
        line.SetPositions(path);

        line.startWidth = lineWidth;
        line.endWidth = lineWidth;
        line.startColor = material.color;
        line.endColor = material.color;
        line.numCapVertices = 0;
        line.numCornerVertices = 0;
        line.sharedMaterial = material;
        line.sortingOrder = 0;
    }

    private void CreateMaterials()
    {
        desiredMaterial = CreateMaterial(desiredColor);
        loadedMaterial = CreateMaterial(loadedColor);
    }

    private Material CreateMaterial(Color color)
    {
        Material material;

        if (baseMaterial != null)
        {
            material = new Material(baseMaterial);
        }
        else
        {
            Shader shader = Shader.Find("Sprites/Default");

            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Unlit");

            if (shader == null)
                shader = Shader.Find("Unlit/Color");

            if (shader == null)
            {
                Debug.LogError(
                    "StarsLODNodesVisualizer: No suitable shader found."
                );
                return null;
            }

            material = new Material(shader);
        }

        material.color = color;
        return material;
    }

    public void ClearBounds()
    {
        ClearGeneratedObjects();
    }

    private void ClearGeneratedObjects()
    {
        if (generatedRoot != null)
        {
            if (Application.isPlaying)
                Destroy(generatedRoot);
            else
                DestroyImmediate(generatedRoot);

            generatedRoot = null;
        }

        DestroyMaterial(ref desiredMaterial);
        DestroyMaterial(ref loadedMaterial);
    }

    private void DestroyMaterial(ref Material material)
    {
        if (material == null)
            return;

        if (Application.isPlaying)
            Destroy(material);
        else
            DestroyImmediate(material);

        material = null;
    }

    private void OnEnable()
    {
        if (generatedRoot != null)
            generatedRoot.SetActive(true);
    }

    private void OnDisable()
    {
        if (generatedRoot != null)
            generatedRoot.SetActive(false);
    }

    private void OnDestroy()
    {
        ClearGeneratedObjects();
    }
}
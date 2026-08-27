using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(Renderer))]
public sealed class TfogVolume : MonoBehaviour
{
    private static readonly List<TfogVolume> activeVolumes = new List<TfogVolume>();
    public static IReadOnlyList<TfogVolume> ActiveVolumes => activeVolumes;

    [Header("体积")]
    [Min(0.001f)] public float density = 0.55f;
    [Range(0.001f, 0.5f)] public float edgeFade = 0.12f;
    [Min(0.01f)] public float proximityFade = 1.5f;
    [Range(8, 64)] public int stepCount = 40;

    [Header("形状")]
    [Range(0f, 0.95f)] public float shapeCutoff = 0.2f;
    [Range(0.1f, 8f)] public float shapeExponent = 1.2f;
    [Range(0f, 1f)] public float detailStrength = 0.35f;
    [Range(0.1f, 8f)] public float detailExponent = 1.1f;
    public Vector3 primaryTiling = new Vector3(0.09f, 0.12f, 0.09f);
    public Vector3 detailTiling = new Vector3(0.28f, 0.36f, 0.28f);

    [Header("流动")]
    public Vector3 flowDirection = new Vector3(0.08f, 0.015f, 0.04f);
    [Min(0f)] public float flowSpeed = 0.28f;
    [Min(0f)] public float detailSpeedMultiplier = 1.45f;

    [Header("外观")]
    public Color fogColor = Color.black;
    [Range(0f, 1f)] public float heightFadeStart = 0.55f;
    [Range(0.001f, 1f)] public float heightFadeDistance = 0.35f;

    private Renderer volumeRenderer;

    private void OnEnable()
    {
        volumeRenderer = GetComponent<Renderer>();
        volumeRenderer.forceRenderingOff = true;
        if (!activeVolumes.Contains(this))
            activeVolumes.Add(this);
    }

    private void OnDisable()
    {
        activeVolumes.Remove(this);
        if (volumeRenderer != null)
            volumeRenderer.forceRenderingOff = false;
    }
}


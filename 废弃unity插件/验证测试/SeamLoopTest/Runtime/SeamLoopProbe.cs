using System;
using UnityEngine;

namespace Wasteland.Wardrobe.SeamTest
{
    [Serializable] public sealed class SeamLoopFixture
    {
        public string schema;
        public int schemaVersion;
        public string templateId;
        public string referenceBone;
        public Vector3[] sourceMiddle;
        public Vector3[] sourceLower;
        public Vector3[] targetMiddle;
        public Vector3[] targetLower;
        public int interfaceCount;
        public bool closeLastToFirst;
    }

    public sealed class SeamLoopProbe : MonoBehaviour
    {
        public TextAsset fixtureJson;
        public float tolerance = 0.000002f;
        [TextArea(4, 14)] public string lastReport;

        public bool ValidateNow(out string report)
        {
            if (fixtureJson == null) { report = "FAIL: missing fixture JSON"; lastReport = report; return false; }
            var data = JsonUtility.FromJson<SeamLoopFixture>(fixtureJson.text);
            if (data == null) { report = "FAIL: invalid fixture JSON"; lastReport = report; return false; }
            bool counts = data.sourceMiddle?.Length == 39 && data.sourceLower?.Length == 62 &&
                          data.targetMiddle?.Length == 72 && data.targetLower?.Length == 72 && data.interfaceCount == 72;
            float maximum = 0f;
            if (data.targetMiddle != null && data.targetLower != null)
                for (int i = 0; i < Mathf.Min(data.targetMiddle.Length, data.targetLower.Length); i++)
                    maximum = Mathf.Max(maximum, Vector3.Distance(data.targetMiddle[i], data.targetLower[i]));
            bool finite = AllFinite(data.sourceMiddle) && AllFinite(data.sourceLower) && AllFinite(data.targetMiddle) && AllFinite(data.targetLower);
            bool nonDegenerate = MinimumEdge(data.targetMiddle) > 1e-8f && MinimumEdge(data.targetLower) > 1e-8f;
            bool passed = counts && finite && nonDegenerate && data.closeLastToFirst && maximum <= tolerance;
            report = $"{(passed ? "PASS" : "FAIL")} {data.templateId}\n" +
                     $"Source middle/lower: {data.sourceMiddle?.Length ?? 0}/{data.sourceLower?.Length ?? 0}\n" +
                     $"Target middle/lower: {data.targetMiddle?.Length ?? 0}/{data.targetLower?.Length ?? 0}\n" +
                     $"Pair max error: {maximum:E9}\nLoop closure: {data.closeLastToFirst}\nFinite: {finite}, non-degenerate: {nonDegenerate}\n" +
                     $"Reference: {data.referenceBone}";
            lastReport = report;
            return passed;
        }

        static bool AllFinite(Vector3[] values)
        {
            if (values == null) return false;
            foreach (var v in values)
                if (float.IsNaN(v.x) || float.IsInfinity(v.x) || float.IsNaN(v.y) || float.IsInfinity(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.z)) return false;
            return true;
        }

        static float MinimumEdge(Vector3[] values)
        {
            if (values == null || values.Length < 3) return 0f;
            float result = float.PositiveInfinity;
            for (int i = 0; i < values.Length; i++) result = Mathf.Min(result, Vector3.Distance(values[i], values[(i + 1) % values.Length]));
            return result;
        }
    }
}

using System;
using System.IO;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class GpLongestEdgeV07AutoRunner
{
    // Re-run marker revision 2: paired seam order is aligned before FBX export.
    const string Marker = "Assets/h换装系统/test/run_gp_manual_full_v08.txt";

    static GpLongestEdgeV07AutoRunner()
    {
        EditorApplication.update -= Poll;
        EditorApplication.update += Poll;
    }

    static void Poll()
    {
        if (!File.Exists(Marker))
        {
            EditorApplication.update -= Poll;
            return;
        }
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            return;
        EditorApplication.update -= Poll;
        File.Delete(Marker);
        try
        {
            GpNamedGroupFinalWeldTest.RunBatch();
        }
        catch (Exception exception)
        {
            const string failure = "Assets/h换装系统/SeamLoopTest/Reports/GpManualFullV08Failure.txt";
            Directory.CreateDirectory(Path.GetDirectoryName(failure));
            File.WriteAllText(failure, exception.ToString());
            Debug.LogException(exception);
        }
        AssetDatabase.Refresh();
    }
}

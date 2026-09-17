using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DDDDD.Wardrobe.Editor
{
    public static class DDDDDWardrobeAdjustmentCsvImporter
    {
        const string MaleAssetPath = "Assets/DDDDD/Compatibility/DDDDD_WardrobeAdjustmentTable.asset";
        const string FemaleAssetPath = "Assets/DDDDD/Compatibility/DDDDD_Female_WardrobeAdjustmentTable.asset";
        const string SeamColorCsvPath =
            "Assets/DDDDD/Compatibility/DDDDD_SeamColorRules_v2_4.csv";

        [MenuItem("Tools/DDDDD/导入服装搭配修正 CSV")]
        public static void ImportFromMenu()
        {
            string csvPath = EditorUtility.OpenFilePanel("选择 DDDDD 搭配修正 CSV", "", "csv");
            if (string.IsNullOrEmpty(csvPath)) return;
            Import(csvPath, null);
        }

        public static void ImportDefaultForBatch()
        {
            string maleCsvPath = Path.GetFullPath(
                "Assets/DDDDD/Compatibility/DDDDD_服装搭配修正表_v1.csv");
            string femaleCsvPath = Path.GetFullPath(
                "Assets/DDDDD/Compatibility/DDDDD_女性服装搭配修正表_v1.csv");
            DDDDDWardrobeAdjustmentTable male = Import(maleCsvPath, MaleAssetPath);
            DDDDDWardrobeAdjustmentTable female = Import(femaleCsvPath, FemaleAssetPath);
            ImportSeamRules(Path.GetFullPath(
                "Assets/DDDDD/Compatibility/DDDDD_Male_SeamRules_v2_3.csv"), male);
            ImportSeamRules(Path.GetFullPath(
                "Assets/DDDDD/Compatibility/DDDDD_Female_SeamRules_v2_2.csv"), female);
            ImportSeamColorRules(Path.GetFullPath(SeamColorCsvPath));
        }

        [MenuItem("Tools/DDDDD/Import Seam Color Rules CSV")]
        public static void ImportSeamColorRulesFromMenu()
        {
            string csvPath = EditorUtility.OpenFilePanel(
                "Select DDDDD seam color rules CSV", "", "csv");
            if (string.IsNullOrEmpty(csvPath)) return;
            ImportSeamColorRules(csvPath);
        }

        public static void ImportSeamColorRules(string csvPath)
        {
            if (!File.Exists(csvPath))
                throw new FileNotFoundException("Seam color rules CSV was not found.", csvPath);
            List<string[]> rows = ParseCsv(File.ReadAllText(csvPath, new UTF8Encoding(true)));
            if (rows.Count < 2) throw new InvalidDataException("Seam color rules CSV has no rows.");
            Dictionary<string, int> columns = rows[0]
                .Select((name, index) => (name: name.Trim(), index))
                .ToDictionary(value => value.name, value => value.index,
                    StringComparer.OrdinalIgnoreCase);
            string[] required =
            {
                "Gender", "RuleId", "Enabled", "Seam", "FirstOutfit", "SecondOutfit",
                "Mode", "SourceLinearR", "SourceLinearG", "SourceLinearB",
                "TargetLinearR", "TargetLinearG", "TargetLinearB", "TransitionRings",
                "Strength", "SourceSampleCount", "TargetSampleCount", "ApplyInPreview",
                "ApplyOnFinal", "Priority", "SampleRecord", "Note",
            };
            foreach (string name in required)
                if (!columns.ContainsKey(name))
                    throw new InvalidDataException("Seam color rules CSV is missing column: " + name);

            var imported = new Dictionary<DDDDDCharacterGender, List<DDDDDSeamColorRule>>();
            for (int rowIndex = 1; rowIndex < rows.Count; rowIndex++)
            {
                string[] row = rows[rowIndex];
                if (row.All(string.IsNullOrWhiteSpace)) continue;
                string Get(string name) => columns[name] < row.Length ? row[columns[name]].Trim() : "";
                DDDDDCharacterGender gender =
                    ParseEnum<DDDDDCharacterGender>(Get("Gender"), rowIndex + 1);
                var rule = new DDDDDSeamColorRule
                {
                    ruleId = Get("RuleId"),
                    enabled = ParseBool(Get("Enabled")),
                    seam = ParseEnum<DDDDDSeamKind>(Get("Seam"), rowIndex + 1),
                    firstOutfit = ParseInt(Get("FirstOutfit"), rowIndex + 1),
                    secondOutfit = ParseInt(Get("SecondOutfit"), rowIndex + 1),
                    mode = ParseEnum<DDDDDSeamColorMode>(Get("Mode"), rowIndex + 1),
                    sourceSampleLinear = new Color(
                        ParseFloat(Get("SourceLinearR"), rowIndex + 1),
                        ParseFloat(Get("SourceLinearG"), rowIndex + 1),
                        ParseFloat(Get("SourceLinearB"), rowIndex + 1), 1f),
                    targetSampleLinear = new Color(
                        ParseFloat(Get("TargetLinearR"), rowIndex + 1),
                        ParseFloat(Get("TargetLinearG"), rowIndex + 1),
                        ParseFloat(Get("TargetLinearB"), rowIndex + 1), 1f),
                    transitionRings = ParseInt(Get("TransitionRings"), rowIndex + 1),
                    strength = ParseFloat(Get("Strength"), rowIndex + 1),
                    sourceSampleCount = ParseInt(Get("SourceSampleCount"), rowIndex + 1),
                    targetSampleCount = ParseInt(Get("TargetSampleCount"), rowIndex + 1),
                    applyInPreview = ParseBool(Get("ApplyInPreview")),
                    applyOnFinal = ParseBool(Get("ApplyOnFinal")),
                    priority = ParseInt(Get("Priority"), rowIndex + 1),
                    sampleRecord = Get("SampleRecord"),
                    note = Get("Note"),
                };
                if (!imported.TryGetValue(gender, out List<DDDDDSeamColorRule> rules))
                    imported[gender] = rules = new List<DDDDDSeamColorRule>();
                rules.Add(rule);
            }

            foreach (DDDDDCharacterGender gender in
                     Enum.GetValues(typeof(DDDDDCharacterGender)).Cast<DDDDDCharacterGender>())
            {
                string assetPath = gender == DDDDDCharacterGender.Female
                    ? FemaleAssetPath : MaleAssetPath;
                DDDDDWardrobeAdjustmentTable table =
                    AssetDatabase.LoadAssetAtPath<DDDDDWardrobeAdjustmentTable>(assetPath);
                if (table == null)
                    throw new InvalidOperationException("Import size/seam tables before seam colors: " + assetPath);
                imported.TryGetValue(gender, out List<DDDDDSeamColorRule> rules);
                table.ReplaceImportedSeamColorRules("2.4", gender,
                    rules ?? new List<DDDDDSeamColorRule>());
                EditorUtility.SetDirty(table);
                Debug.Log($"DDDDD_SEAM_COLOR_TABLE_IMPORTED gender={gender} " +
                          $"rules={(rules == null ? 0 : rules.Count)} asset={assetPath}");
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        [MenuItem("Tools/DDDDD/Import Seam Rules CSV")]
        public static void ImportSeamRulesFromMenu()
        {
            string csvPath = EditorUtility.OpenFilePanel("Select DDDDD seam rules CSV", "", "csv");
            if (string.IsNullOrEmpty(csvPath)) return;
            ImportSeamRules(csvPath, null);
        }

        public static DDDDDWardrobeAdjustmentTable ImportSeamRules(string csvPath,
            DDDDDWardrobeAdjustmentTable table)
        {
            if (!File.Exists(csvPath))
                throw new FileNotFoundException("Seam rules CSV was not found.", csvPath);
            List<string[]> rows = ParseCsv(File.ReadAllText(csvPath, new UTF8Encoding(true)));
            if (rows.Count < 2) throw new InvalidDataException("Seam rules CSV has no rows.");

            Dictionary<string, int> columns = rows[0]
                .Select((name, index) => (name: name.Trim(), index))
                .ToDictionary(value => value.name, value => value.index,
                    StringComparer.OrdinalIgnoreCase);
            string[] required =
            {
                "Gender", "RuleId", "Enabled", "Seam", "FirstOutfit", "SecondOutfit",
                "CorrespondenceMode", "ForcedShift", "ForcedReverse", "MinimumImprovementRatio",
                "EnableLimbTracking", "MaximumTrackingCorrectionMm", "MaximumTrackingRotationDeg",
                "MinimumPcaAnisotropy", "TransitionMode", "MeetingMode", "TransitionRings", "TransitionRadiusMm",
                "EnableSmoothing", "SmoothingRings", "EnablePlanarize", "PlanarizeLimitMm",
                "MaximumSnapDistanceMm", "SyncBoundaryWeights", "ApplyInPreview", "ApplyOnFinal",
                "Priority", "Note",
            };
            foreach (string name in required)
                if (!columns.ContainsKey(name))
                    throw new InvalidDataException("Seam rules CSV is missing column: " + name);

            var imported = new List<DDDDDSeamConnectionRule>();
            DDDDDCharacterGender? importedGender = null;
            for (int rowIndex = 1; rowIndex < rows.Count; rowIndex++)
            {
                string[] row = rows[rowIndex];
                if (row.All(string.IsNullOrWhiteSpace)) continue;
                string Get(string name) => columns[name] < row.Length ? row[columns[name]].Trim() : "";
                DDDDDCharacterGender rowGender =
                    ParseEnum<DDDDDCharacterGender>(Get("Gender"), rowIndex + 1);
                if (importedGender.HasValue && importedGender.Value != rowGender)
                    throw new InvalidDataException("One seam CSV can contain only one gender.");
                importedGender = rowGender;
                imported.Add(new DDDDDSeamConnectionRule
                {
                    ruleId = Get("RuleId"),
                    enabled = ParseBool(Get("Enabled")),
                    seam = ParseEnum<DDDDDSeamKind>(Get("Seam"), rowIndex + 1),
                    firstOutfit = ParseInt(Get("FirstOutfit"), rowIndex + 1),
                    secondOutfit = ParseInt(Get("SecondOutfit"), rowIndex + 1),
                    correspondenceMode = ParseEnum<DDDDDSeamCorrespondenceMode>(
                        Get("CorrespondenceMode"), rowIndex + 1),
                    forcedShift = ParseInt(Get("ForcedShift"), rowIndex + 1),
                    forcedReverse = ParseBool(Get("ForcedReverse")),
                    minimumImprovementRatio = ParseFloat(Get("MinimumImprovementRatio"), rowIndex + 1),
                    enableLimbTracking = ParseBool(Get("EnableLimbTracking")),
                    maximumTrackingCorrectionMillimeters = ParseFloat(
                        Get("MaximumTrackingCorrectionMm"), rowIndex + 1),
                    maximumTrackingRotationDegrees = ParseFloat(
                        Get("MaximumTrackingRotationDeg"), rowIndex + 1),
                    minimumPcaAnisotropy = ParseFloat(Get("MinimumPcaAnisotropy"), rowIndex + 1),
                    transitionMode = ParseEnum<DDDDDSeamTransitionMode>(
                        Get("TransitionMode"), rowIndex + 1),
                    meetingMode = ParseEnum<DDDDDSeamMeetingMode>(
                        Get("MeetingMode"), rowIndex + 1),
                    transitionRings = ParseInt(Get("TransitionRings"), rowIndex + 1),
                    transitionRadiusMillimeters = ParseFloat(Get("TransitionRadiusMm"), rowIndex + 1),
                    enableSmoothing = ParseBool(Get("EnableSmoothing")),
                    smoothingRings = ParseInt(Get("SmoothingRings"), rowIndex + 1),
                    enablePlanarize = ParseBool(Get("EnablePlanarize")),
                    planarizeLimitMillimeters = ParseFloat(Get("PlanarizeLimitMm"), rowIndex + 1),
                    maximumSnapDistanceMillimeters = ParseFloat(Get("MaximumSnapDistanceMm"), rowIndex + 1),
                    syncBoundaryWeights = ParseBool(Get("SyncBoundaryWeights")),
                    applyInPreview = ParseBool(Get("ApplyInPreview")),
                    applyOnFinal = ParseBool(Get("ApplyOnFinal")),
                    priority = ParseInt(Get("Priority"), rowIndex + 1),
                    note = Get("Note"),
                });
            }

            if (!importedGender.HasValue)
                throw new InvalidDataException("Seam rules CSV has no importable rows.");
            if (table == null)
            {
                string path = importedGender.Value == DDDDDCharacterGender.Female
                    ? FemaleAssetPath : MaleAssetPath;
                table = AssetDatabase.LoadAssetAtPath<DDDDDWardrobeAdjustmentTable>(path);
                if (table == null)
                    throw new InvalidOperationException("Import the size table before seam rules: " + path);
            }
            if (table.Gender != importedGender.Value)
                throw new InvalidDataException("Seam CSV gender does not match the target table.");
            string version = csvPath.IndexOf("v2_3", StringComparison.OrdinalIgnoreCase) >= 0
                ? "2.3" : "2.2";
            table.ReplaceImportedSeamRules(version, importedGender.Value, imported);
            EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"DDDDD_SEAM_TABLE_IMPORTED gender={importedGender.Value} " +
                      $"rules={imported.Count} asset={AssetDatabase.GetAssetPath(table)}");
            return table;
        }

        public static DDDDDWardrobeAdjustmentTable Import(string csvPath, string assetPath)
        {
            if (!File.Exists(csvPath)) throw new FileNotFoundException("找不到搭配修正 CSV。", csvPath);
            List<string[]> rows = ParseCsv(File.ReadAllText(csvPath, new UTF8Encoding(true)));
            if (rows.Count < 2) throw new InvalidDataException("搭配修正 CSV 没有数据行。");

            Dictionary<string, int> columns = rows[0]
                .Select((name, index) => (name: name.Trim(), index))
                .ToDictionary(value => value.name, value => value.index, StringComparer.OrdinalIgnoreCase);
            string[] required =
            {
                "Gender", "RuleId", "Enabled", "FirstSlot", "FirstOutfit", "SecondSlot", "SecondOutfit",
                "Action", "RadialInsetMm", "AxialOffsetMm", "TransitionRings",
                "ApplyInPreview", "ApplyOnFinal", "Priority", "Note",
            };
            foreach (string name in required)
                if (!columns.ContainsKey(name)) throw new InvalidDataException("CSV 缺少列：" + name);

            var imported = new List<DDDDDWardrobeAdjustmentRule>();
            DDDDDCharacterGender? importedGender = null;
            for (int rowIndex = 1; rowIndex < rows.Count; rowIndex++)
            {
                string[] row = rows[rowIndex];
                if (row.All(string.IsNullOrWhiteSpace)) continue;
                string Get(string name) => columns[name] < row.Length ? row[columns[name]].Trim() : "";
                DDDDDCharacterGender rowGender =
                    ParseEnum<DDDDDCharacterGender>(Get("Gender"), rowIndex + 1);
                if (importedGender.HasValue && importedGender.Value != rowGender)
                    throw new InvalidDataException("单个 CSV 只能包含一种性别的规则。");
                importedGender = rowGender;
                imported.Add(new DDDDDWardrobeAdjustmentRule
                {
                    ruleId = Get("RuleId"),
                    enabled = ParseBool(Get("Enabled")),
                    firstSlot = ParseEnum<DDDDDWardrobeSlot>(Get("FirstSlot"), rowIndex + 1),
                    firstOutfit = ParseInt(Get("FirstOutfit"), rowIndex + 1),
                    secondSlot = ParseEnum<DDDDDWardrobeSlot>(Get("SecondSlot"), rowIndex + 1),
                    secondOutfit = ParseInt(Get("SecondOutfit"), rowIndex + 1),
                    action = ParseEnum<DDDDDWardrobeAdjustmentAction>(Get("Action"), rowIndex + 1),
                    radialInsetMillimeters = ParseFloat(Get("RadialInsetMm"), rowIndex + 1),
                    axialOffsetMillimeters = ParseFloat(Get("AxialOffsetMm"), rowIndex + 1),
                    transitionRings = ParseInt(Get("TransitionRings"), rowIndex + 1),
                    applyInPreview = ParseBool(Get("ApplyInPreview")),
                    applyOnFinal = ParseBool(Get("ApplyOnFinal")),
                    priority = ParseInt(Get("Priority"), rowIndex + 1),
                    note = Get("Note"),
                });
            }

            if (!importedGender.HasValue)
                throw new InvalidDataException("搭配修正 CSV 没有可导入的数据行。");
            if (string.IsNullOrWhiteSpace(assetPath))
                assetPath = importedGender.Value == DDDDDCharacterGender.Female
                    ? FemaleAssetPath : MaleAssetPath;

            string directory = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            EnsureAssetFolders(directory);
            DDDDDWardrobeAdjustmentTable table =
                AssetDatabase.LoadAssetAtPath<DDDDDWardrobeAdjustmentTable>(assetPath);
            if (table == null)
            {
                table = ScriptableObject.CreateInstance<DDDDDWardrobeAdjustmentTable>();
                AssetDatabase.CreateAsset(table, assetPath);
            }
            table.ReplaceImportedRules("2.1", importedGender.Value, imported);
            EditorUtility.SetDirty(table);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"DDDDD_ADJUSTMENT_TABLE_IMPORTED gender={importedGender.Value} " +
                      $"rules={imported.Count} asset={assetPath}");
            return table;
        }

        static List<string[]> ParseCsv(string text)
        {
            var rows = new List<string[]>();
            var row = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;
            for (int index = 0; index < text.Length; index++)
            {
                char value = text[index];
                if (value == '"')
                {
                    if (quoted && index + 1 < text.Length && text[index + 1] == '"')
                    {
                        cell.Append('"');
                        index++;
                    }
                    else quoted = !quoted;
                }
                else if (value == ',' && !quoted)
                {
                    row.Add(cell.ToString());
                    cell.Clear();
                }
                else if ((value == '\r' || value == '\n') && !quoted)
                {
                    if (value == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                    row.Add(cell.ToString());
                    cell.Clear();
                    if (row.Any(item => !string.IsNullOrWhiteSpace(item))) rows.Add(row.ToArray());
                    row.Clear();
                }
                else cell.Append(value);
            }
            if (cell.Length > 0 || row.Count > 0)
            {
                row.Add(cell.ToString());
                if (row.Any(item => !string.IsNullOrWhiteSpace(item))) rows.Add(row.ToArray());
            }
            return rows;
        }

        static T ParseEnum<T>(string value, int row) where T : struct
        {
            if (!Enum.TryParse(value, true, out T result))
                throw new InvalidDataException($"CSV 第 {row} 行无法识别 {typeof(T).Name}：{value}");
            return result;
        }

        static bool ParseBool(string value) =>
            value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1" || value == "是";

        static int ParseInt(string value, int row)
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result))
                throw new InvalidDataException($"CSV 第 {row} 行整数无效：{value}");
            return result;
        }

        static float ParseFloat(string value, int row)
        {
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result))
                throw new InvalidDataException($"CSV 第 {row} 行数值无效：{value}");
            return result;
        }

        static void EnsureAssetFolders(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureAssetFolders(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }
}

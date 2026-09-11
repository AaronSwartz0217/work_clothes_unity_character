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
            Import(maleCsvPath, MaleAssetPath);
            Import(femaleCsvPath, FemaleAssetPath);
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
            table.ReplaceImportedRules("2.0", importedGender.Value, imported);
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

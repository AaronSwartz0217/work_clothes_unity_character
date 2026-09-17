using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DDDDD.Wardrobe.Editor
{
    /// <summary>
    /// Imports the four DDDDD character PBR sets and applies the same URP/Lit
    /// inputs to both the regular and vertex-color seam materials.
    /// </summary>
    public static class DDDDDPbrMaterialConfigurator
    {
        private const string SeamShaderName = "DDDDD/Seam Color Transition Lit";
        private const string ReportPath = "Assets/DDDDD/Validation/2026-09-17_DDDDD_PBR材质配置验证.txt";

        private sealed class MaterialSet
        {
            public string Name;
            public string BaseMap;
            public string NormalMap;
            public string MetallicSmoothnessMap;
            public string RegularMaterial;
            public string SeamMaterial;
        }

        private static readonly MaterialSet[] Sets =
        {
            new MaterialSet
            {
                Name = "男-初始",
                BaseMap = "Assets/DDDDD/Textures/初始_basecolor.jpg",
                NormalMap = "Assets/DDDDD/Textures/初始_normal.jpg",
                MetallicSmoothnessMap = "Assets/DDDDD/Textures/初始_metallic_smoothness.png",
                RegularMaterial = "Assets/DDDDD/Materials/初始.mat",
                SeamMaterial = "Assets/DDDDD/Materials/初始_接缝颜色.mat"
            },
            new MaterialSet
            {
                Name = "男-久经沙场",
                BaseMap = "Assets/DDDDD/Textures/久经沙场_basecolor.jpg",
                NormalMap = "Assets/DDDDD/Textures/久经沙场_normal.jpg",
                MetallicSmoothnessMap = "Assets/DDDDD/Textures/久经沙场_metallic_smoothness.png",
                RegularMaterial = "Assets/DDDDD/Materials/久经沙场.mat",
                SeamMaterial = "Assets/DDDDD/Materials/久经沙场_接缝颜色.mat"
            },
            new MaterialSet
            {
                Name = "女-初始",
                BaseMap = "Assets/DDDDD/Female/Textures/女初始_basecolor.jpg",
                NormalMap = "Assets/DDDDD/Female/Textures/女初始_normal.jpg",
                MetallicSmoothnessMap = "Assets/DDDDD/Female/Textures/女初始_metallic_smoothness.png",
                RegularMaterial = "Assets/DDDDD/Materials/女初始.mat",
                SeamMaterial = "Assets/DDDDD/Materials/女初始_接缝颜色.mat"
            },
            new MaterialSet
            {
                Name = "女-运动",
                BaseMap = "Assets/DDDDD/Female/Textures/女运动_basecolor.jpg",
                NormalMap = "Assets/DDDDD/Female/Textures/女运动_normal.jpg",
                MetallicSmoothnessMap = "Assets/DDDDD/Female/Textures/女运动_metallic_smoothness.png",
                RegularMaterial = "Assets/DDDDD/Materials/女运动.mat",
                SeamMaterial = "Assets/DDDDD/Materials/女运动_接缝颜色.mat"
            }
        };

        [MenuItem("DDDDD/PBR/配置男女角色 PBR 材质")]
        public static void ConfigureFromMenu()
        {
            ConfigureInternal(true);
        }

        public static void ConfigureForBatch()
        {
            ConfigureInternal(false);
        }

        private static void ConfigureInternal(bool showDialog)
        {
            var messages = new List<string>
            {
                "DDDDD 男女 PBR 材质配置验证",
                "日期: 2026-09-17",
                "规则: MetallicSmoothness RGB=Metallic, A=1-Roughness",
                "规则: 全部普通/接缝材质 Smoothness=0.5",
                string.Empty
            };

            try
            {
                Shader seamShader = Shader.Find(SeamShaderName);
                if (seamShader == null)
                    throw new InvalidOperationException("找不到接缝 PBR Shader: " + SeamShaderName);

                foreach (MaterialSet set in Sets)
                {
                    ConfigureImporter(set.BaseMap, TextureImporterType.Default, true, false);
                    ConfigureImporter(set.NormalMap, TextureImporterType.NormalMap, false, false);
                    ConfigureImporter(set.MetallicSmoothnessMap, TextureImporterType.Default, false, true);
                }

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                foreach (MaterialSet set in Sets)
                {
                    Texture2D baseMap = RequireAsset<Texture2D>(set.BaseMap);
                    Texture2D normalMap = RequireAsset<Texture2D>(set.NormalMap);
                    Texture2D metallicSmoothness = RequireAsset<Texture2D>(set.MetallicSmoothnessMap);
                    Material regular = RequireAsset<Material>(set.RegularMaterial);
                    Material seam = RequireAsset<Material>(set.SeamMaterial);

                    ConfigureMaterial(regular, baseMap, normalMap, metallicSmoothness);
                    seam.shader = seamShader;
                    ConfigureMaterial(seam, baseMap, normalMap, metallicSmoothness);

                    ValidateMaterial(set, regular, seam, baseMap, normalMap, metallicSmoothness);
                    messages.Add($"PASS {set.Name}: 普通材质与接缝材质均已配置 Base/Normal/MetallicSmoothness");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "Assets/DDDDD/Validation");
                messages.Add(string.Empty);
                messages.Add("DDDDD_PBR_CONFIGURATION_PASS");
                File.WriteAllLines(ReportPath, messages);
                AssetDatabase.ImportAsset(ReportPath, ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.SaveAssets();
                Debug.Log("DDDDD_PBR_CONFIGURATION_PASS\n" + string.Join("\n", messages));

                if (showDialog)
                    EditorUtility.DisplayDialog("DDDDD PBR", "四套男女角色 PBR 材质配置完成。", "确定");
            }
            catch (Exception exception)
            {
                messages.Add(string.Empty);
                messages.Add("FAIL: " + exception);
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "Assets/DDDDD/Validation");
                File.WriteAllLines(ReportPath, messages);
                AssetDatabase.Refresh();
                Debug.LogException(exception);
                if (showDialog)
                    EditorUtility.DisplayDialog("DDDDD PBR 配置失败", exception.Message, "确定");
                throw;
            }
        }

        private static void ConfigureImporter(
            string path,
            TextureImporterType textureType,
            bool sRgb,
            bool alphaFromInput)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
                throw new FileNotFoundException("找不到贴图或 TextureImporter", path);

            bool changed = false;
            if (importer.textureType != textureType) { importer.textureType = textureType; changed = true; }
            if (importer.sRGBTexture != sRgb) { importer.sRGBTexture = sRgb; changed = true; }
            if (!importer.mipmapEnabled) { importer.mipmapEnabled = true; changed = true; }
            if (importer.maxTextureSize != 4096) { importer.maxTextureSize = 4096; changed = true; }
            if (importer.textureCompression != TextureImporterCompression.CompressedHQ)
            {
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                changed = true;
            }
            TextureImporterAlphaSource expectedAlpha = alphaFromInput
                ? TextureImporterAlphaSource.FromInput
                : TextureImporterAlphaSource.None;
            if (importer.alphaSource != expectedAlpha) { importer.alphaSource = expectedAlpha; changed = true; }

            if (changed)
                importer.SaveAndReimport();
        }

        private static void ConfigureMaterial(
            Material material,
            Texture baseMap,
            Texture normalMap,
            Texture metallicSmoothness)
        {
            material.SetTexture("_BaseMap", baseMap);
            material.SetTexture("_MainTex", baseMap);
            material.SetTexture("_BumpMap", normalMap);
            material.SetTexture("_MetallicGlossMap", metallicSmoothness);
            material.SetFloat("_WorkflowMode", 1f);
            material.SetFloat("_Metallic", 1f);
            // Global scale applied to the packed smoothness alpha channel.
            material.SetFloat("_Smoothness", 0.5f);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.DisableKeyword("_SPECULAR_SETUP");
            material.DisableKeyword("_SPECGLOSSMAP");
            material.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            EditorUtility.SetDirty(material);
        }

        private static void ValidateMaterial(
            MaterialSet set,
            Material regular,
            Material seam,
            Texture baseMap,
            Texture normalMap,
            Texture metallicSmoothness)
        {
            if (regular.shader == null || regular.shader.name != "Universal Render Pipeline/Lit")
                throw new InvalidOperationException(set.Name + " 普通材质不是 URP/Lit");
            if (seam.shader == null || seam.shader.name != SeamShaderName)
                throw new InvalidOperationException(set.Name + " 接缝材质没有使用接缝 PBR Shader");

            foreach (Material material in new[] { regular, seam })
            {
                if (material.GetTexture("_BaseMap") != baseMap ||
                    material.GetTexture("_BumpMap") != normalMap ||
                    material.GetTexture("_MetallicGlossMap") != metallicSmoothness)
                    throw new InvalidOperationException(set.Name + " 材质贴图引用不完整: " + material.name);
                if (!material.IsKeywordEnabled("_NORMALMAP") ||
                    !material.IsKeywordEnabled("_METALLICSPECGLOSSMAP"))
                    throw new InvalidOperationException(set.Name + " PBR 关键字没有启用: " + material.name);
                if (!Mathf.Approximately(material.GetFloat("_Smoothness"), 0.5f))
                    throw new InvalidOperationException(set.Name + " Smoothness 不是 0.5: " + material.name);
            }
        }

        private static T RequireAsset<T>(string path) where T : UnityEngine.Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null)
                throw new FileNotFoundException("Unity 资源不存在或无法导入", path);
            return asset;
        }

    }
}

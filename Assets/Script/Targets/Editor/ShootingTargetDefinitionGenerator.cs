using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public sealed class ShootingTargetDefinitionGenerator : EditorWindow
{
    private GameObject model;
    private string jsonPath = "Assets/StreamingAssets/Targets/shooting_target.json";

    [MenuItem("Tools/Targets/Generate Definition From Model")]
    private static void Open()
    {
        GetWindow<ShootingTargetDefinitionGenerator>("Target Definition");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Generate model object names into a target definition.", EditorStyles.wordWrappedLabel);
        EditorGUILayout.Space();
        GameObject selectedModel = (GameObject)EditorGUILayout.ObjectField("Imported Model", model, typeof(GameObject), false);
        if (selectedModel != model)
        {
            model = selectedModel;
            jsonPath = GetDefinitionPath(model);
        }

        EditorGUILayout.LabelField("Definition JSON", jsonPath);

        using (new EditorGUI.DisabledScope(model == null || string.IsNullOrWhiteSpace(jsonPath)))
        {
            if (GUILayout.Button("Generate / Update"))
            {
                Generate();
            }
        }
    }

    private void Generate()
    {
        string assetPath = AssetDatabase.GetAssetPath(model);
        if (string.IsNullOrEmpty(assetPath) || !assetPath.StartsWith("Assets/", StringComparison.Ordinal))
        {
            EditorUtility.DisplayDialog("Invalid model", "Select an imported model asset inside the project's Assets folder.", "OK");
            return;
        }

        // Always bind the output to this source asset, so separate .blend models
        // cannot accidentally append their parts to the same definition.
        jsonPath = GetDefinitionPath(assetPath);

        string fullJsonPath = Path.GetFullPath(jsonPath);
        string assetsRoot = Path.GetFullPath("Assets").TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullJsonPath.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase))
        {
            EditorUtility.DisplayDialog("Invalid path", "The definition JSON must be inside the project's Assets folder.", "OK");
            return;
        }

        try
        {
            DamageableDefinition definition = File.Exists(fullJsonPath)
                ? JsonUtility.FromJson<DamageableDefinition>(File.ReadAllText(fullJsonPath))
                : null;
            if (definition == null)
            {
                definition = new DamageableDefinition
                {
                    id = Path.GetFileNameWithoutExtension(jsonPath),
                    displayName = model.name,
                    totalHealth = 100f
                };
            }

            List<DamageablePartDefinition> parts = definition.parts == null
                ? new List<DamageablePartDefinition>()
                : definition.parts.Where(part => part != null).ToList();
            HashSet<string> knownNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int added = 0;

            foreach (Transform item in model.GetComponentsInChildren<Transform>(true))
            {
                if (!HasRenderable(item.gameObject) || !knownNames.Add(item.name))
                {
                    continue;
                }

                string generatedId = MakeId(item.name);
                DamageablePartDefinition part = parts.FirstOrDefault(existing =>
                    string.Equals(existing.id, generatedId, StringComparison.OrdinalIgnoreCase)
                    || (existing.colliderNames ?? Array.Empty<string>()).Any(alias => string.Equals(alias, item.name, StringComparison.OrdinalIgnoreCase)));

                if (part == null)
                {
                    part = new DamageablePartDefinition
                    {
                        id = generatedId,
                        displayName = item.name,
                        colliderNames = Array.Empty<string>(),
                        takesDamage = true,
                        damageMultiplier = 1f,
                        criticalDamageTarget = "thorax",
                        blackedPartDamageMultiplier = 0.5f,
                        blackedPartSpreadMultiplier = 1f,
                        blackedPartSpreadTargets = Array.Empty<string>(),
                        lethalDamageMultiplier = 1f,
                        blackedLethalDamageMultiplier = 1f,
                        health = 100f
                    };
                    parts.Add(part);
                    added++;
                }

                // The imported hierarchy owns object names; damage values and links remain hand-authored.
                part.colliderNames ??= Array.Empty<string>();
                if (!part.colliderNames.Any(alias => string.Equals(alias, item.name, StringComparison.OrdinalIgnoreCase)))
                {
                    part.colliderNames = part.colliderNames.Concat(new[] { item.name }).ToArray();
                }
            }

            definition.parts = parts.ToArray();
            Directory.CreateDirectory(Path.GetDirectoryName(fullJsonPath));
            File.WriteAllText(fullJsonPath, JsonUtility.ToJson(definition, true) + Environment.NewLine);
            AssetDatabase.Refresh();
            EditorUtility.DisplayDialog("Definition updated", $"Updated model names. Added {added} new part(s); existing damage settings were preserved.", "OK");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorUtility.DisplayDialog("Generation failed", exception.Message, "OK");
        }
    }

    private static string GetDefinitionPath(GameObject selectedModel)
    {
        if (selectedModel == null)
        {
            return "Assets/StreamingAssets/Targets/shooting_target.json";
        }

        return GetDefinitionPath(AssetDatabase.GetAssetPath(selectedModel));
    }

    private static string GetDefinitionPath(string modelAssetPath)
    {
        string modelName = Path.GetFileNameWithoutExtension(modelAssetPath);
        string definitionId = MakeId(modelName);
        if (string.IsNullOrEmpty(definitionId))
        {
            definitionId = "target";
        }

        return Path.Combine("Assets", "StreamingAssets", "Targets", definitionId + ".json").Replace('\\', '/');
    }

    private static bool HasRenderable(GameObject gameObject)
    {
        return gameObject.GetComponent<MeshRenderer>() != null
            || gameObject.GetComponent<SkinnedMeshRenderer>() != null
            || gameObject.GetComponent<MeshFilter>() != null;
    }

    private static string MakeId(string value)
    {
        char[] chars = value.ToLowerInvariant().Where(character => char.IsLetterOrDigit(character) || character == ' ').ToArray();
        return string.Join("_", new string(chars).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
    }
}

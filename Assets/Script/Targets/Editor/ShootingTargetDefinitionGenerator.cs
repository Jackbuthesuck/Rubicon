using System;
using System.Collections.Generic;
using System.Globalization;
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
        EditorGUILayout.HelpBox(
            "Generate / Update writes the full schema. Truncate Default Fields removes only known fields whose values equal their C# defaults.",
            MessageType.Info);

        using (new EditorGUI.DisabledScope(model == null || string.IsNullOrWhiteSpace(jsonPath)))
        {
            if (GUILayout.Button("Generate / Update (Full JSON)"))
            {
                Generate();
            }

            using (new EditorGUI.DisabledScope(!File.Exists(Path.GetFullPath(jsonPath))))
            {
                if (GUILayout.Button("Truncate Default Fields"))
                {
                    TruncateExistingDefinition();
                }
            }
        }
    }

    private void TruncateExistingDefinition()
    {
        string assetPath = AssetDatabase.GetAssetPath(model);
        if (string.IsNullOrEmpty(assetPath) || !assetPath.StartsWith("Assets/", StringComparison.Ordinal))
        {
            EditorUtility.DisplayDialog("Invalid model", "Select an imported model asset inside the project's Assets folder.", "OK");
            return;
        }

        jsonPath = GetDefinitionPath(assetPath);
        string fullJsonPath = Path.GetFullPath(jsonPath);
        if (!File.Exists(fullJsonPath))
        {
            EditorUtility.DisplayDialog("Definition not found", $"Generate the full definition first: {jsonPath}", "OK");
            return;
        }

        try
        {
            string json = File.ReadAllText(fullJsonPath);
            DamageableDefinition definition = JsonUtility.FromJson<DamageableDefinition>(json);
            if (definition == null || definition.parts == null)
            {
                EditorUtility.DisplayDialog("Invalid definition", "The selected JSON is not a valid target definition.", "OK");
                return;
            }

            int removedFields = 0;
            List<string> lines = new List<string>();
            foreach (string line in json.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                if (IsDefaultFieldLine(line))
                {
                    removedFields++;
                    continue;
                }

                lines.Add(line);
            }

            RemoveTrailingCommas(lines);
            File.WriteAllText(fullJsonPath, string.Join(Environment.NewLine, lines).TrimEnd() + Environment.NewLine);
            AssetDatabase.Refresh();
            EditorUtility.DisplayDialog("Definition truncated", $"Removed {removedFields} field(s) equal to their C# defaults from {jsonPath}.", "OK");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            EditorUtility.DisplayDialog("Truncation failed", exception.Message, "OK");
        }
    }

    private static bool IsDefaultFieldLine(string line)
    {
        string trimmed = line.Trim();
        if (!trimmed.StartsWith("\"", StringComparison.Ordinal))
        {
            return false;
        }

        int keyEnd = trimmed.IndexOf('"', 1);
        int colon = trimmed.IndexOf(':', keyEnd + 1);
        if (keyEnd <= 1 || colon < 0)
        {
            return false;
        }

        string key = trimmed.Substring(1, keyEnd - 1);
        string value = trimmed.Substring(colon + 1).Trim().TrimEnd(',').Trim();
        switch (key)
        {
            case "totalHealth":
                return IsNumber(value, 100f);
            case "stamina":
                return IsNumber(value, -1f);
            case "takesDamage":
                return value == "true";
            case "armorOnly":
            case "armorDegradesWithHealth":
            case "disableOnDestroy":
            case "partOnlyDamage":
                return value == "false";
            case "damageMultiplier":
            case "blackedPartSpreadMultiplier":
            case "lethalDamageMultiplier":
            case "blackedLethalDamageMultiplier":
                return IsNumber(value, 1f);
            case "criticalDamageTarget":
                return value == "\"thorax\"";
            case "criticalDamageMultiplier":
            case "armor":
                return IsNumber(value, 0f);
            case "blackedPartDamageMultiplier":
                return IsNumber(value, 0.5f);
            case "blackedPartSpreadTargets":
            case "colliderNames":
                return value == "[]";
            case "lethalPart":
            case "explodeOnDestroy":
                return value == "false";
            case "explosionDamage":
            case "explosionRadius":
                return IsNumber(value, 0f);
            case "health":
                return IsNumber(value, 100f);
            default:
                return false;
        }
    }

    private static bool IsNumber(string value, float expected)
    {
        return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float actual)
            && Mathf.Approximately(actual, expected);
    }

    private static void RemoveTrailingCommas(List<string> lines)
    {
        for (int index = 1; index < lines.Count; index++)
        {
            string trimmed = lines[index].TrimStart();
            if (trimmed != "}" && trimmed != "}," && trimmed != "]" && trimmed != "],")
            {
                continue;
            }

            int previousIndex = index - 1;
            while (previousIndex >= 0 && string.IsNullOrWhiteSpace(lines[previousIndex]))
            {
                previousIndex--;
            }

            if (previousIndex >= 0)
            {
                string previousLine = lines[previousIndex].TrimEnd();
                if (previousLine.EndsWith(",", StringComparison.Ordinal))
                {
                    lines[previousIndex] = previousLine.Substring(0, previousLine.Length - 1);
                }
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

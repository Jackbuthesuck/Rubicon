using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public sealed partial class ShootingTarget
{
    private string GetDefinitionObjectName()
    {
        return string.IsNullOrWhiteSpace(prefabDefinitionName) ? gameObject.name : prefabDefinitionName;
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        GameObject prefabRoot = PrefabUtility.GetNearestPrefabInstanceRoot(gameObject);
        GameObject prefabAsset = prefabRoot != null
            ? PrefabUtility.GetCorrespondingObjectFromSource(prefabRoot)
            : null;

        if (prefabAsset == null && PrefabUtility.IsPartOfPrefabAsset(gameObject))
        {
            prefabAsset = PrefabUtility.GetOutermostPrefabInstanceRoot(gameObject);
            if (prefabAsset == null)
            {
                prefabAsset = gameObject.transform.root.gameObject;
            }
        }

        if (prefabAsset != null)
        {
            prefabDefinitionName = prefabAsset.name;
        }
    }
#endif

    private static string GetDefinitionIdFromObjectName(string objectName)
    {
        if (string.IsNullOrWhiteSpace(objectName))
        {
            return "target";
        }

        string name = objectName.Trim();
        const string cloneSuffix = "(Clone)";
        if (name.EndsWith(cloneSuffix, StringComparison.OrdinalIgnoreCase))
        {
            name = name.Substring(0, name.Length - cloneSuffix.Length).TrimEnd();
        }

        System.Text.StringBuilder id = new System.Text.StringBuilder(name.Length);
        bool previousWasSeparator = true;
        foreach (char character in name)
        {
            if (char.IsLetterOrDigit(character))
            {
                id.Append(char.ToLowerInvariant(character));
                previousWasSeparator = false;
            }
            else if (!previousWasSeparator)
            {
                id.Append('_');
                previousWasSeparator = true;
            }
        }

        if (id.Length > 0 && id[id.Length - 1] == '_')
        {
            id.Length--;
        }

        return id.Length > 0 ? id.ToString() : "target";
    }

    private static string GetDefinitionPath(string objectName)
    {
        return Path.Combine(Application.streamingAssetsPath, "Targets", GetDefinitionIdFromObjectName(objectName) + ".json");
    }

    private static bool HasDefinitionForObjectName(string objectName)
    {
        return File.Exists(GetDefinitionPath(objectName));
    }

    private DamageableDefinition LoadDefinition()
    {
        string definitionObjectName = GetDefinitionObjectName();
        string definitionId = GetDefinitionIdFromObjectName(definitionObjectName);
        string jsonPath = GetDefinitionPath(definitionObjectName);
        if (File.Exists(jsonPath))
        {
            try
            {
                DamageableDefinition loaded = JsonUtility.FromJson<DamageableDefinition>(File.ReadAllText(jsonPath));
                if (loaded != null && loaded.parts != null && loaded.parts.Length > 0)
                {
                    return loaded;
                }
            }
            catch (Exception exception)
            {
                Debug.LogError($"Could not load shooting target definition '{jsonPath}': {exception.Message}", this);
            }
        }

        if (fallbackDefinition != null)
        {
            DamageableDefinition fallback = JsonUtility.FromJson<DamageableDefinition>(fallbackDefinition.text);
            if (fallback != null && fallback.parts != null && fallback.parts.Length > 0)
            {
                return fallback;
            }
        }

        Debug.LogError($"No valid target definition found for object '{gameObject.name}' at '{jsonPath}'.", this);
        return new DamageableDefinition
        {
            id = definitionId,
            displayName = gameObject.name,
            totalHealth = 0f,
            parts = Array.Empty<DamageablePartDefinition>()
        };
    }

    private void BindColliders()
    {
        Collider[] colliders = GetComponentsInChildren<Collider>(true);
        partsById.Clear();
        foreach (DamageablePartDefinition partDefinition in definition.parts)
        {
            if (partDefinition == null)
            {
                continue;
            }

            TargetPartState part = new TargetPartState
            {
                Definition = partDefinition,
                CurrentHealth = partDefinition.takesDamage || partDefinition.armorOnly
                    ? Mathf.Max(0f, partDefinition.health)
                    : 0f
            };
            parts.Add(part);
            partsById[Normalize(partDefinition.id)] = part;
            foreach (Collider collider in colliders)
            {
                if (collider != null && MatchesPart(collider.name, partDefinition))
                {
                    colliderParts[collider] = part;
                    part.Colliders.Add(collider);
                    AddRenderers(collider, part);
                }
            }
        }

        SyncPartHealthDisplay();

        if (colliderParts.Count == 0 && definition.parts.Length > 0)
        {
            Debug.LogError(
                $"No colliders matched any part of {definition.displayName}. Check colliderNames and imported object names.",
                this);
        }
    }

    private void AddRenderers(Collider collider, TargetPartState part)
    {
        foreach (Renderer renderer in collider.GetComponentsInChildren<Renderer>(true))
        {
            part.Renderers.Add(renderer);
        }
    }

    private void SyncPartHealthDisplay()
    {
        partHealth.Clear();
        foreach (TargetPartState part in parts)
        {
            partHealth.Add(new DamageablePartHealthDisplay
            {
                id = part.Definition.id,
                displayName = part.Definition.displayName,
                currentHealth = part.CurrentHealth,
                maximumHealth = Mathf.Max(0f, part.Definition.health),
                broken = part.CurrentHealth <= 0f
            });
        }
    }

    private static bool MatchesPart(string colliderName, DamageablePartDefinition part)
    {
        string normalizedColliderName = Normalize(colliderName);
        if (normalizedColliderName == Normalize(part.id) || normalizedColliderName == Normalize(part.displayName))
        {
            return true;
        }

        foreach (string alias in part.colliderNames)
        {
            string normalizedAlias = Normalize(alias);
            if (!string.IsNullOrEmpty(normalizedAlias)
                && (normalizedColliderName.Contains(normalizedAlias) || normalizedAlias.Contains(normalizedColliderName)))
            {
                return true;
            }
        }

        return false;
    }

    private static string Normalize(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        char[] characters = value.ToLowerInvariant().ToCharArray();
        int writeIndex = 0;
        foreach (char character in characters)
        {
            if (character >= 'a' && character <= 'z' || character >= '0' && character <= '9')
            {
                characters[writeIndex++] = character;
            }
        }

        return new string(characters, 0, writeIndex);
    }
}

using System.Collections.Generic;
using UnityEngine;

public sealed partial class ShootingTarget
{
    public override bool ApplyHit(Collider hitCollider, AmmoDefinition ammo)
    {
        if (IsDestroyed || hitCollider == null || ammo == null || !colliderParts.TryGetValue(hitCollider, out TargetPartState part))
        {
            return false;
        }

        float effectiveArmor = Mathf.Max(0f, part.Definition.armor);
        if (part.Definition.armorDegradesWithHealth && part.Definition.takesDamage)
        {
            float maximumPartHealth = Mathf.Max(0f, part.Definition.health);
            float condition = maximumPartHealth > 0f
                ? Mathf.Clamp01(part.CurrentHealth / maximumPartHealth)
                : 0f;
            effectiveArmor *= condition;
        }

        float penetrationRatio = effectiveArmor <= 0f
            ? 1f
            : Mathf.Clamp01((ammo.penetration + 1f) / (effectiveArmor + 1f));
        bool armorBlocked = effectiveArmor > 0f && ammo.penetration <= effectiveArmor;
        if (!part.Definition.takesDamage && !part.Definition.armorOnly)
        {
            FlashPart(part, armorBlocked ? Color.white : Color.red);
            return true;
        }

        float effectiveDamageMultiplier = Mathf.Max(0f, part.Definition.damageMultiplier);
        float impactDamage = Mathf.Max(0f, ammo.damage) * effectiveDamageMultiplier * penetrationRatio;
        bool partWasAlreadyDead = part.CurrentHealth <= 0f;
        List<DamageChainHit> chainHits = new List<DamageChainHit>();
        float damage = ApplyDamage(part, impactDamage);
        damage += ApplyCriticalDamage(part, impactDamage, chainHits);
        if (partWasAlreadyDead)
        {
            damage += SpreadBlackedPartDamage(part, impactDamage, new HashSet<TargetPartState>(), chainHits);
        }

        Color dimRed = new Color(0.45f, 0f, 0f, 1f);
        Color flashColor = part.CurrentHealth <= 0f
            ? armorBlocked ? Color.gray : dimRed
            : armorBlocked ? Color.white : Color.red;
        FlashPart(part, flashColor);

        Debug.Log(
            $"{definition.displayName} hit {part.Definition.displayName}: {damage:0.##} damage, part {part.CurrentHealth:0.##}/{part.Definition.health}, target {totalCurrentHealth:0.##}/{definition.totalHealth}.",
            this);
        if (IsDestroyed && respawnRoutine == null)
        {
            totalCurrentHealth = 0f;
            SetTargetVisible(false);
            respawnRoutine = StartCoroutine(RespawnAfterDelay());
        }

        SyncPartHealthDisplay();
        UpdateHealthBarFill();
        UpdateHealthBar();
        ShakeHealthBar(impactDamage);
        healthBarView?.ShowChainDamage(BuildDamageChain(part));
        return true;
    }

    private float ApplyDamage(TargetPartState part, float damage)
    {
        float incomingDamage = Mathf.Max(0f, damage);
        if (part.Definition.armorOnly && !part.Definition.takesDamage)
        {
            totalCurrentHealth = Mathf.Max(0f, totalCurrentHealth - incomingDamage);
            return incomingDamage;
        }

        bool partWasAlreadyBroken = part.CurrentHealth <= 0f;
        float appliedPartDamage = Mathf.Min(incomingDamage, part.CurrentHealth);
        part.CurrentHealth -= appliedPartDamage;
        if (!partWasAlreadyBroken && part.CurrentHealth <= 0f && part.Definition.disableOnDestroy)
        {
            SetPartVisible(part, false);
        }
        if (!partWasAlreadyBroken && part.CurrentHealth <= 0f && part.Definition.explodeOnDestroy)
        {
            TriggerPartExplosion(part);
        }

        if (part.Definition.partOnlyDamage)
        {
            return 0f;
        }

        float healthPoolDamage = part.Definition.lethalPart
            ? incomingDamage
                * Mathf.Max(0f, part.Definition.lethalDamageMultiplier)
                * (partWasAlreadyBroken ? Mathf.Max(0f, part.Definition.blackedLethalDamageMultiplier) : 1f)
            : appliedPartDamage;
        totalCurrentHealth = Mathf.Max(0f, totalCurrentHealth - healthPoolDamage);
        return healthPoolDamage;
    }

    private static void SetPartVisible(TargetPartState part, bool visible)
    {
        foreach (Renderer renderer in part.Renderers)
        {
            if (renderer != null) renderer.enabled = visible;
        }

        foreach (Collider collider in part.Colliders)
        {
            if (collider != null) collider.enabled = visible;
        }
    }

    private void TriggerPartExplosion(TargetPartState part)
    {
        if (part.ExplosionTriggered)
        {
            return;
        }

        part.ExplosionTriggered = true;
        float radius = Mathf.Max(0f, part.Definition.explosionRadius);
        Vector3 position = transform.position;
        if (part.Renderers.Count > 0)
        {
            Bounds bounds = default;
            bool hasBounds = false;
            foreach (Renderer renderer in part.Renderers)
            {
                if (renderer == null) continue;
                if (!hasBounds) { bounds = renderer.bounds; hasBounds = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            if (hasBounds) position = bounds.center;
        }

        CreateExplosionEffect(position, radius);
        if (radius <= 0f || part.Definition.explosionDamage <= 0f)
        {
            return;
        }

        Collider[] colliders = Physics.OverlapSphere(position, radius);
        Dictionary<PlayerVitals, float> closestDistances = new Dictionary<PlayerVitals, float>();
        foreach (Collider collider in colliders)
        {
            if (collider == null) continue;
            PlayerVitals vitals = collider.GetComponentInParent<PlayerVitals>();
            if (vitals == null || vitals.IsDead) continue;
            float distance = Vector3.Distance(position, collider.ClosestPoint(position));
            if (!closestDistances.TryGetValue(vitals, out float previousDistance) || distance < previousDistance)
            {
                closestDistances[vitals] = distance;
            }
        }

        foreach (KeyValuePair<PlayerVitals, float> entry in closestDistances)
        {
            float falloff = Mathf.Clamp01(1f - entry.Value / radius);
            entry.Key.Damage(part.Definition.explosionDamage * falloff);
        }
    }

    private static void CreateExplosionEffect(Vector3 position, float radius)
    {
        GameObject effectObject = new GameObject("Target Part Explosion");
        effectObject.transform.position = position;
        ParticleSystem particles = effectObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.35f;
        main.loop = false;
        main.startLifetime = 0.45f;
        main.startSpeed = Mathf.Max(1f, radius * 1.4f);
        main.startSize = Mathf.Max(0.18f, radius * 0.16f);
        main.startColor = new Color(1f, 0.42f, 0.08f, 0.9f);
        main.maxParticles = 48;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 32) });
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = Mathf.Max(0.1f, radius * 0.18f);

        ParticleSystemRenderer particleRenderer = effectObject.GetComponent<ParticleSystemRenderer>();
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Particles/Standard Unlit")
            ?? Shader.Find("Sprites/Default");
        Material material = shader != null ? new Material(shader) : null;
        if (material != null) particleRenderer.material = material;
        particles.Play();
        Object.Destroy(effectObject, 1.5f);
        if (material != null) Object.Destroy(material, 1.5f);
    }

    private float ApplyCriticalDamage(TargetPartState sourcePart, float impactDamage, List<DamageChainHit> chainHits)
    {
        if (sourcePart.Definition.lethalPart || sourcePart.Definition.criticalDamageMultiplier <= 0f)
        {
            return 0f;
        }

        if (!partsById.TryGetValue(Normalize(sourcePart.Definition.criticalDamageTarget), out TargetPartState criticalPart)
            || criticalPart == sourcePart
            || (!criticalPart.Definition.lethalPart && criticalPart.CurrentHealth <= 0f))
        {
            return 0f;
        }

        return ApplyDamageThroughChain(
            criticalPart,
            Mathf.Max(0f, impactDamage) * sourcePart.Definition.criticalDamageMultiplier,
            new HashSet<TargetPartState>(),
            chainHits);
    }

    private float ApplyDamageThroughChain(
        TargetPartState part,
        float damage,
        HashSet<TargetPartState> visitedParts,
        List<DamageChainHit> chainHits)
    {
        bool partWasAlreadyBroken = part.CurrentHealth <= 0f;
        float appliedDamage = ApplyDamage(part, damage);
        chainHits.Add(new DamageChainHit
        {
            DisplayName = part.Definition.displayName,
            Damage = Mathf.Max(0f, damage),
            MaximumHealth = Mathf.Max(0f, part.Definition.health),
            RemainingHealth = Mathf.Max(0f, part.CurrentHealth)
        });
        if (partWasAlreadyBroken)
        {
            appliedDamage += SpreadBlackedPartDamage(part, damage, visitedParts, chainHits);
        }

        return appliedDamage;
    }

    private float SpreadBlackedPartDamage(
        TargetPartState sourcePart,
        float impactDamage,
        HashSet<TargetPartState> visitedParts,
        List<DamageChainHit> chainHits)
    {
        if (!visitedParts.Add(sourcePart))
        {
            return 0f;
        }

        float spreadDamage = Mathf.Max(0f, impactDamage)
            * Mathf.Max(0f, sourcePart.Definition.blackedPartDamageMultiplier)
            * Mathf.Max(0f, sourcePart.Definition.blackedPartSpreadMultiplier);
        List<TargetPartState> spreadTargets = new List<TargetPartState>();
        foreach (string targetId in sourcePart.Definition.blackedPartSpreadTargets)
        {
            if (partsById.TryGetValue(Normalize(targetId), out TargetPartState targetPart)
                && !visitedParts.Contains(targetPart)
                && !spreadTargets.Contains(targetPart))
            {
                spreadTargets.Add(targetPart);
            }
        }

        if (spreadTargets.Count == 0)
        {
            return 0f;
        }

        float damagePerPart = spreadDamage / spreadTargets.Count;
        float appliedDamage = 0f;
        foreach (TargetPartState targetPart in spreadTargets)
        {
            appliedDamage += ApplyDamageThroughChain(targetPart, damagePerPart, visitedParts, chainHits);
        }

        return appliedDamage;
    }

    private List<DamageChainHit> BuildDamageChain(TargetPartState sourcePart)
    {
        List<DamageChainHit> chain = new List<DamageChainHit>();
        AppendDamageChain(sourcePart, new HashSet<TargetPartState>(), chain);
        return chain;
    }

    private void AppendDamageChain(
        TargetPartState part,
        HashSet<TargetPartState> visitedParts,
        List<DamageChainHit> chain)
    {
        if (part == null || !visitedParts.Add(part))
        {
            return;
        }

        chain.Add(new DamageChainHit
        {
            DisplayName = part.Definition.displayName,
            Damage = 0f,
            MaximumHealth = Mathf.Max(0f, part.Definition.health),
            RemainingHealth = Mathf.Max(0f, part.CurrentHealth)
        });

        if (part.Definition.lethalPart)
        {
            return;
        }

        List<TargetPartState> nextParts = new List<TargetPartState>();
        foreach (string targetId in part.Definition.blackedPartSpreadTargets)
        {
            AddChainTarget(targetId, part, nextParts, visitedParts);
        }

        if (nextParts.Count == 0)
        {
            AddChainTarget(part.Definition.criticalDamageTarget, part, nextParts, visitedParts);
        }

        foreach (TargetPartState nextPart in nextParts)
        {
            AppendDamageChain(nextPart, visitedParts, chain);
        }
    }

    private void AddChainTarget(
        string targetId,
        TargetPartState sourcePart,
        List<TargetPartState> nextParts,
        HashSet<TargetPartState> visitedParts)
    {
        if (string.IsNullOrWhiteSpace(targetId)
            || !partsById.TryGetValue(Normalize(targetId), out TargetPartState targetPart)
            || targetPart == sourcePart
            || targetPart.Definition.takesDamage == false
            || visitedParts.Contains(targetPart)
            || nextParts.Contains(targetPart))
        {
            return;
        }

        nextParts.Add(targetPart);
    }
}

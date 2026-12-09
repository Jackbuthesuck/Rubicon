# Target definition JSON

Target definitions live in `Assets/StreamingAssets/Targets/<prefab-name>.json`. The target loader chooses the file from the target prefab name. See [`ShootingTargetDefinitionBinding.cs`](../Assets/Script/Targets/ShootingTargetDefinitionBinding.cs) for loading and collider binding, [`DamageableDefinition.cs`](../Assets/Script/Targets/DamageableDefinition.cs) for the serialized fields, and [`ShootingTargetDamage.cs`](../Assets/Script/Targets/ShootingTargetDamage.cs) for damage calculations.

## Top-level fields

| Field | Meaning |
| --- | --- |
| `id` | Definition identifier exposed as the target ID. Keep it stable and use a JSON-friendly value such as `test_vehical_target`. |
| `displayName` | Human-readable target name used by the health-bar UI and hit log. |
| `totalHealth` | Target-wide health pool and the maximum shown by the health bar. Ordinary non-lethal parts drain this pool only as their own health is removed; `lethalPart` hits can drain it independently. |
| `stamina` | Currently only controls whether the target status overlay shows its stamina bar: values `>= 0` show it, negative values hide it. The value is not otherwise consumed by target damage logic. |
| `parts` | Array of part definitions. Each part is bound to matching child colliders and supplies its health/damage rules. |

## Part fields

| Field | Meaning |
| --- | --- |
| `id` | Stable part key. Used to index the part and as the reference key for `criticalDamageTarget` and `blackedPartSpreadTargets`. |
| `displayName` | Friendly part name for logs and the damage-chain UI. Also accepted as a collider-name match. |
| `colliderNames` | Imported collider/object names that should bind to this part. Matching ignores case and punctuation; aliases use substring matching, so prefer specific names to avoid accidental overlap. `id` and `displayName` are normalized exact matches. |
| `takesDamage` | If false, the part's own health is not depleted. Normally a hit only flashes it; combine with `armorOnly` to still apply armor reduction and pass remaining damage to target health. |
| `armorOnly` | With `takesDamage: false`, allows this part to keep applying its armor reduction while passing the remaining hit damage to the target-wide health pool. The part's own health is not depleted. Use for fixed, non-destructible body armor. |
| `partOnlyDamage` | If true, damage reduces this part's health but does not drain target-wide health. Use with `disableOnDestroy` for independently breakable components such as wheels. |
| `damageMultiplier` | Multiplies ammo damage for the struck part before armor penetration is applied. Values below zero are treated as zero. |
| `armor` | Reduces the impact damage by `clamp01((ammo penetration + 1) / (armor + 1))`. Zero or negative armor gives full damage. A penetration value at or below armor changes the hit flash to the blocked color, but does **not** make damage zero. |
| `armorDegradesWithHealth` | If true and the part takes damage, scales its armor linearly by remaining part-health fraction before calculating penetration. At half health, it has half its configured armor; at zero health, no armor remains. |
| `health` | This part's own health. The part becomes blacked/broken at zero. Non-lethal parts only drain target-wide health by the amount of their remaining part health removed. |
| `criticalDamageTarget` | Part `id` that receives transferred critical damage. This is a part link, not a collider name. The link is ignored if the multiplier is zero, it is missing, points back to the source, the source part is lethal, or the target is already-broken and non-lethal. |
| `criticalDamageMultiplier` | Fraction of the struck part's post-armor impact damage sent to `criticalDamageTarget` (for example, `0.1` means 10%). It is a deterministic damage fraction, **not** a chance or a hit-location multiplier. A non-lethal critical target that is already broken will not receive this transfer. |
| `lethalPart` | If true, incoming damage drains target-wide health even after the part's own health is depleted. If false, the target pool is drained only by part health actually removed. |
| `lethalDamageMultiplier` | Multiplier applied to damage against the target-wide health pool for a `lethalPart`. |
| `blackedLethalDamageMultiplier` | Additional total-health multiplier for hits on a `lethalPart` after that part is already broken. It has no effect on non-lethal parts. |
| `blackedPartDamageMultiplier` | Base multiplier for damage spread when this part was already broken before the hit. |
| `blackedPartSpreadMultiplier` | Additional multiplier on the same blacked-part spread damage. |
| `blackedPartSpreadTargets` | Array of target part `id`s that receive blacked-part spread. Spread damage is divided equally across the listed, valid, non-duplicate targets; an empty list means no spread. Already-broken targets can continue the spread chain. |
| `explodeOnDestroy` | If true, trigger one explosion effect when the part first reaches zero health. It also damages nearby `PlayerVitals` once, with linear distance falloff. The trigger resets when the target respawns. |
| `explosionDamage` | Maximum damage dealt at the explosion center. Damage falls linearly to zero at `explosionRadius`. |
| `explosionRadius` | Radius in world units for explosion damage. A non-positive radius or damage disables player damage (the configured part still emits a small visual burst). |
| `disableOnDestroy` | If true, reaching zero part health disables that part's bound renderers and colliders without destroying the whole target. It is restored when the target respawns. |

Fields omitted from JSON use the defaults declared on `DamageablePartDefinition`; many older JSON entries intentionally omit values that are at their defaults.

## Generating and truncating JSON

Open **Tools > Targets > Generate Definition From Model** and select the imported model from a `.blend` asset. **Generate / Update (Full JSON)** writes every serialized definition/part field. Existing hand-authored values are retained; generated collider names are added from the model hierarchy.

After generating, **Truncate Default Fields** is an optional cleanup pass. It removes only known fields whose values equal the defaults declared by the target definition classes, leaving required IDs/names and non-default values intact. Omitted fields are expected to resolve to those class defaults when the definition is loaded. Generating again writes the full schema back.

## Hit calculation order

1. Match the hit collider to a part using `id`, `displayName`, or `colliderNames`.
2. Calculate impact damage as `max(0, ammo damage) * max(0, damageMultiplier) * penetration ratio`.
3. If `takesDamage` is false, stop after the hit flash.
4. Apply the hit to the struck part and the target-wide health pool according to `lethalPart` rules.
5. If configured, transfer `impact damage * criticalDamageMultiplier` to `criticalDamageTarget`.
6. If the struck part was already broken before this hit, apply configured spread damage to its `blackedPartSpreadTargets`.
7. When any part crosses from positive health to zero, run its configured `explodeOnDestroy` behavior once. This includes parts broken by critical or spread damage.

Critical transfer and blacked-part spread are independent. A part can have a critical link and also spread damage after it is blacked. All part links should reference the part's `id`; comparison is normalized for case and punctuation, so `arm_l` and `Arm L` resolve to the same key.

## Example

In [`test_shooting_target.json`](../Assets/StreamingAssets/Targets/test_shooting_target.json), the pelvis uses `criticalDamageMultiplier: 0.1` and the default `criticalDamageTarget: "thorax"`: a hit applies normal damage to the pelvis and also transfers 10% of the post-armor impact damage to the thorax. The arms similarly transfer 5% to the thorax. In [`test_vehical_target.json`](../Assets/StreamingAssets/Targets/test_vehical_target.json), critical multipliers are `0`, so those parts do not transfer critical damage.

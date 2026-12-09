# Crosshair implementation

This note maps the crosshair UI from its authored pieces to the runtime values that move and style them.

## Main pieces

- [`CrosshairWidget.cs`](../Assets/Script/UI/CrosshairWidget.cs) owns the runtime state and updates the `Image` pieces. It caches each piece's baseline position and size, then applies the active category's geometry and visual state.
- [`CrosshairDefinition.cs`](../Assets/Script/UI/CrosshairDefinition.cs) is the serialized per-weapon-category data: piece images/layout, movement modes, fade rules, gap range, dimensions, and category colors.
- [`CrosshairWidgetEditor.cs`](../Assets/Script/UI/CrosshairWidgetEditor.cs) contains the default layouts and modes for HG, SG, SR, AR, SMG, and LMG. In Edit mode its `OnEnable`/`OnValidate` methods create missing generated pieces and render only the selected category as temporary, non-saved preview copies. Fallback pieces are shown only if that category has no enabled definition.
- [`CrosshairWidgetGeometry.cs`](../Assets/Script/UI/CrosshairWidgetGeometry.cs) contains the helper that hides all non-selected category images.
- [`HUD.cs`](../Assets/Script/UI/HUD.cs) initializes the widget and is the runtime coordinator: it supplies player, weapon, camera, recoil, and obstruction data.
- [`WeaponController.cs`](../Assets/Script/Weapons/WeaponController.cs), [`PlayerController.cs`](../Assets/Script/Player/PlayerController.cs), and [`CameraController.cs`](../Assets/Script/Player/CameraController.cs) provide those values.

## Data flow

```text
WeaponController.Category -----------------+
PlayerController aim/movement/input -------+
CameraController horizontal look ----------+--> HUD.Update()
WeaponController chamber/reload/recoil ----+       |
WeaponController.ShotFired -> HUD callback --------+--> SetAimState(...)
WeaponController muzzle ray -----------------------+--> SetAimRecoilOffset(...)
                                                    +--> SetObstructionAimPoint(...)
```

`HUD.Update()` runs these calls in order: `SetAimState`, `SetAimRecoilOffset`, then `SetObstructionAimPoint`. `HUD` subscribes to the active weapon's `ShotFired` event and forwards its recoil value to `CrosshairWidget.AddRecoil`.

## Shot travel and ballistic behavior

`WeaponController.TryShoot()` chooses the initial direction from the camera aim point and muzzle position, but each pellet now travels over time instead of being resolved by one full-range ray. `SimulateProjectile()` integrates velocity using `Time.deltaTime` in small substeps, applies `Physics.gravity * ammo.gravityMultiplier`, raycasts each traveled segment, and grows a `LineRenderer` tracer along the path. On the first collision it applies the hit through `Damageable.ApplyHit`; otherwise the round ends at `shotDistance`. `AmmoDefinition.projectileSpeed` is in Unity world units per second, and `gravityMultiplier` defaults to 1.

The crosshair remains an aim reference, not a ballistic zeroing solution: it points along the weapon's initial direction and does not compensate for drop at range. The muzzle obstruction indicator is also a straight muzzle ray, so it reports nearby obstruction but does not predict a later ballistic impact.

The ammo `penetration` value already affects damage against target-part armor in `ShootingTarget.ApplyHit`. It does **not** currently let a round pass through colliders; bullets stop at their first valid collision. Physical material penetration needs per-surface resistance/thickness data and is separate from the existing armor damage calculation.

## What changes at runtime

`SetAimState` selects the enabled `CrosshairDefinition` whose `category` matches the active weapon. If no category definition has pieces, the four `Piece1`-`Piece4` images under the widget are the fallback. Changing category swaps which image array is shown and caches that array's baseline geometry.

For the selected pieces, the widget calculates:

- **Gap:** interpolates between `minimumGap` and `maximumGap` using player planar speed, then adds transient shot recoil and chamber pressure. It is clamped to the category's maximum.
- **Piece mode:** `Expand` scales position with the gap, `Stay` keeps position/size, and `Contract` pulls the piece inward and shortens it as movement increases.
- **Movement fade:** each `fadeWhenMoving` entry controls whether a piece fades as speed approaches `fadeEndSpeed`. If that array entry is absent, `runningVisible` is used as the inverse fade rule.
- **Firing fade:** `fadeWhenFiring` decides which pieces use the short firing fade after a shot.
- **Color and visibility:** the main crosshair is hidden unless `PlayerController.IsAiming`; category `defaultColor` is used normally and category `unavailableColor` is used while reload/chambering blocks aim. The HUD currently passes `false` for aim assist.
- **Rotation:** horizontal move input and camera horizontal look are combined and clamped; `HUD` also uses the resulting angle to roll the HUD content.

`AddRecoil` expands the gap and starts the firing fade. Separately, `WeaponController` accumulates smoothed pitch/yaw recoil; the HUD passes those angles to `SetAimRecoilOffset`, which offsets the widget in screen pixels using `recoilAimPixelsPerDegree`.

When aiming, `WeaponController.TryGetObstructedMuzzleAimPoint` casts from the muzzle along its forward direction. If it hits something, `SetObstructionAimPoint` converts that world hit point to the HUD's local coordinates and moves the live crosshair there. The widget creates a centered copy of the active pieces and shows it while the obstruction offset is greater than one UI pixel; the copy uses the widget-level `unavailableColor`. The copy follows the active pieces' gap/size geometry but does not inherit the live widget's position or rotation.

## Where to make changes

- **Change a category's shape:** edit that category under `CrosshairWidget.crosshairs` in the Inspector, including `pieces`, `layoutPieces`, `pieceModes`, and fade arrays. `CrosshairWidgetEditor` seeds missing layouts/pieces from its `PieceSpec` defaults; those defaults are the code locations to edit for a newly generated layout.
- **Change gaps, movement fades, recoil feel, firing fade, chamber effect, or colors:** edit the corresponding serialized fields on `CrosshairWidget` or the matching category's `CrosshairDefinition`.
- **Change what data drives it:** edit the `HUD.Update()` call arguments. Player input/speed comes from `PlayerController`, horizontal look from `CameraController`, and weapon state/recoil/chamber values from `WeaponController`.
- **Change obstruction placement:** edit `WeaponController.TryGetObstructedMuzzleAimPoint` for the ray/hit definition or `CrosshairWidget.SetObstructionAimPoint` for screen-to-UI conversion and ghost visibility.

### Authoring note

At runtime, baseline positions and sizes are read from the selected `Image` RectTransforms by `CachePieceGeometry`. Those transforms are the active geometry for existing serialized images. The editor preview now draws temporary copies and leaves the source transforms at their authored positions, so changing preview category, speed, or recoil does not bake the preview into the scene. `layoutPieces` is used to create pieces when a definition has no images; the editor code also defines `SyncLayoutsFromPieceTransforms`, but it is not currently called. Therefore, changing `layoutPieces` alone does not reposition existing images, and moving existing images does not update `layoutPieces`. The `PieceSpec` defaults seed newly generated definitions when their layout is empty.

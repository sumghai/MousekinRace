using RimWorld;

namespace MousekinRace
{
    // Inherits the base game rocket turret's conditional rendering of turret top based on fuel/ammo status,
    // while still allowing forced targets like regular base game gun turrets
    public class Building_TurretRocketMedieval: Building_TurretRocket
    {
        public override bool HideForceTargetGizmo => false;
    }
}

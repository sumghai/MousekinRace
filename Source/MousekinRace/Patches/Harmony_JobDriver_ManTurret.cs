using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace MousekinRace
{
    // Allow Mousekin stone-throwing turrets (identified by a custom mod extension) to accept stone chunks as ammo
    // This is less destructive than directly patching every chunk with a projectile, as that may interfere with third-party mods with similar functionality
    [HarmonyPatch(typeof(JobDriver_ManTurret), nameof(JobDriver_ManTurret.FindAmmoForTurret))]
    public static class Harmony_JobDriver_ManTurret_FindAmmoForTurret_HandleStoneChunkThrowerTurrets
    {
        public static void Postfix(Pawn pawn, Building_TurretGun gun, ref Thing __result)
        {
            // Ignore non-rock-throwing turrets or cases where (other) ammo has already been found
            if (__result != null || !gun.def.building.turretGunDef.HasModExtension<StoneChunkThrower>())
            {
                return;
            }

            // Look for nearby non-forbidden stone chunks (copied and modified from base game implementation)
            StorageSettings allowedShellsSettings = ((pawn.IsColonist || pawn.IsColonyMech) ? gun.gun.TryGetComp<CompChangeableProjectile>().allowedShellsSettings : null);
            __result = GenClosest.ClosestThingReachable(gun.Position, gun.Map, ThingRequest.ForGroup(ThingRequestGroup.Chunk), PathEndMode.OnCell, TraverseParms.For(pawn), 40f, StoneChunkValidator);
            bool StoneChunkValidator(Thing t)
            {
                if (t.IsForbidden(pawn) || !pawn.CanReserve(t, 10, 1))
                {
                    return false;
                }
                if (allowedShellsSettings != null && !allowedShellsSettings.AllowedToAccept(t))
                {
                    return false;
                }
                return t.def.IsWithinCategory(ThingCategoryDefOf.StoneChunks);
            }
        }
    }
}

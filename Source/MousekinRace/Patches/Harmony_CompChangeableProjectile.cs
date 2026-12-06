using HarmonyLib;
using RimWorld;
using Verse;

namespace MousekinRace
{
    // If a turret weapon takes (projectileless) stone chunks as ammo, use the default projectile defined in the verb
    [HarmonyPatch(typeof(CompChangeableProjectile), nameof(CompChangeableProjectile.Projectile), MethodType.Getter)]
    public static class Harmony_CompChangeableProjectile_Projectile_OverrideForStoneChunkThrowers
    {
        public static void Postfix(CompChangeableProjectile __instance, ref ThingDef __result)
        {
            if (!__instance.Loaded || !__instance.parent.def.HasModExtension<StoneChunkThrower>())
            {
                return;
            }

            VerbProperties verbProps = __instance.parent.def.Verbs.FirstOrDefault(v => v.verbClass == typeof(Verb_Shoot));

            if (verbProps != null)
            {
                __result = verbProps.defaultProjectile;
            }
        }
    }
}

using HarmonyLib;
using RimWorld;
using Verse;

namespace MousekinRace
{
    // If a research project is marked as being equivalent to another research project, automatically complete the other project as well
    [HarmonyPatch(typeof(ResearchManager), nameof(ResearchManager.FinishProject))]
    public static class Harmony_ResearchManager_FinishProject_CompleteEquivalentResearch
    {
        static void Postfix(ResearchProjectDef proj)
        {
            Utils.CompleteEquivalentResearch(proj);
        }
    }
}

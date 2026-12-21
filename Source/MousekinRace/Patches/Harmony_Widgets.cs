using HarmonyLib;
using RimWorld;
using System.Collections.Generic;
using System.Reflection.Emit;
using UnityEngine;
using Verse;

namespace MousekinRace
{
    // Draw the (tinted) faction icon if requested as part of a hyperlink
    [HarmonyPatch(typeof(Widgets), nameof(Widgets.HyperlinkWithIcon))]
    public static class Harmony_Widgets_HyperlinkWithIcon_DrawColoredFactionIcon
    {
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codeMatcher = new CodeMatcher(instructions);

            CodeMatch[] toMatch =
            [
                new CodeMatch(OpCodes.Call, AccessTools.Method(typeof(Widgets), nameof(Widgets.DefIcon), [typeof(Rect), typeof(Def), typeof(ThingDef), typeof(float), typeof(ThingStyleDef), typeof(bool), typeof(Color?), typeof(Material), typeof(int?), typeof(float)]))
            ];

            CodeInstruction[] toInsert =
            [
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(Dialog_InfoCard.Hyperlink), nameof(Dialog_InfoCard.Hyperlink.faction))),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Harmony_Widgets_HyperlinkWithIcon_DrawColoredFactionIcon), nameof(DrawFactionIcon)))
            ];

            codeMatcher.MatchStartForward(toMatch);
            codeMatcher.RemoveInstruction();
            codeMatcher.Insert(toInsert);

            return codeMatcher.InstructionEnumeration();
        }

        public static void DrawFactionIcon(Rect rect, Def def, ThingDef stuffDef, float scale, ThingStyleDef thingStyleDef, bool drawPlaceholder, Color? color, Material material, int? graphicIndexOverride, float alpha, Faction faction)
        {
            if (faction == null || faction.def.FactionIcon == null)
            {
                Widgets.DefIcon(rect, def, stuffDef, scale, thingStyleDef, drawPlaceholder, color, material, graphicIndexOverride, alpha);
                return;
            }

            Color oldColor = GUI.color;

            Color factionColor = faction.Color;
            GUI.color = new Color(factionColor.r, factionColor.g, factionColor.b, factionColor.a * alpha);

            Widgets.DrawTextureFitted(rect, faction.def.FactionIcon, scale);

            GUI.color = oldColor;
        }
    }
}
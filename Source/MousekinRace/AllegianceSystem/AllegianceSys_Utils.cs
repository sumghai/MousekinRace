using CommunityToolkit.HighPerformance;
using RimWorld;
using RimWorld.Planet;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using Verse.AI;

namespace MousekinRace
{
    public static class AllegianceSys_Utils
    {
        public static TaggedString FactionNameWithDefiniteArticle(TaggedString name)
        {
            return name.RawText.IndexOf("DefiniteArticle".Translate(), StringComparison.OrdinalIgnoreCase) >= 0 ? name : "DefiniteArticle".Translate() + " " + name;
        }
        
        public static TaggedString MembershipToFactionLabel(Faction faction, bool coloredFactionName = false)
        {
            TaggedString factionNameRendered = coloredFactionName ? faction.Name.Colorize(faction.Color) : faction.Name;
            AlliableFactionExtension factionExtension = faction.def.GetModExtension<AlliableFactionExtension>();

            return "MousekinRace_AllegianceSys_SubtitleFactionRelationship".Translate(factionExtension.membershipTypeLabel, FactionNameWithDefiniteArticle(factionNameRendered));
        }

        public static bool FactionJoinRequirementsMet(Faction faction)
        {
            AlliableFactionExtension factionExt = faction.def.GetModExtension<AlliableFactionExtension>();

            return GenDate.DaysPassedSinceSettle >= factionExt.joinRequirements.minDaysPassedSinceSettle
                    && Utils.PercentColonistsAreMousekins() >= factionExt.joinRequirements.minMousekinPopulationPercentage
                    && faction.PlayerGoodwill >= factionExt.joinRequirements.minGoodwill;
        }

        public static void SyncRelationsWithAllegianceFaction(Faction allegianceFaction)
        {
            // Fetch the allegiance faction's list of relations with third-party factions that:
            // - are not null
            // - is not the player faction itself
            // - are not temporary factions (typically quest-related)
            // - are not explicitly listed as their enemy via AlliableFactionExtension
            List<FactionRelation> allegianceFactionRelations = allegianceFaction.relations.Where(facRel => facRel.other != null && facRel.other != Faction.OfPlayer && !facRel.other.temporary && !allegianceFaction.def.GetModExtension<AlliableFactionExtension>().hostileToFactionTypes.Contains(facRel.other.def)).ToList();

            // Fetch the player faction's list of relations with temporary third-party factions (from quests)
            List<FactionRelation> playerFactionRelations = Faction.OfPlayer.relations.Where(facRel => facRel.other != null &&  facRel.other.temporary).ToList();

            // Fix relations with temporary factions that are marked as hostile but have positive goodwill
            foreach (FactionRelation relation in playerFactionRelations)
            {
                if (relation.kind == FactionRelationKind.Hostile && relation.baseGoodwill > 0)
                { 
                    relation.baseGoodwill = -relation.baseGoodwill;
                }
            }

            // Compile the final list of faction relationships to be shared by both the player and the allegiance faction
            List<FactionRelation> unifiedFactionRelations = new();
            unifiedFactionRelations.AddRange(allegianceFactionRelations);
            unifiedFactionRelations.AddRange(playerFactionRelations);

            // Update the relations for both the player and allegiance faction with the compiled data
            foreach (FactionRelation relation in unifiedFactionRelations)
            { 
                Faction otherFaction = relation.other;
                FactionRelationKind otherRelationKind = relation.kind;
                int otherRelationGoodwill = relation.baseGoodwill;

                // Cannot use Faction.OfPlayer.SetRelationDirect(otherFaction, otherRelationKind, false),
                // as player goodwill with otherFaction would override it
                Faction.OfPlayer.RelationWith(otherFaction).baseGoodwill = otherRelationGoodwill;
                otherFaction.RelationWith(Faction.OfPlayer).baseGoodwill = otherRelationGoodwill;

                allegianceFaction.SetRelationDirect(otherFaction, otherRelationKind, false);
                allegianceFaction.RelationWith(otherFaction).baseGoodwill = otherRelationGoodwill;
                otherFaction.SetRelationDirect(allegianceFaction, otherRelationKind, false);
                otherFaction.RelationWith(allegianceFaction).baseGoodwill = otherRelationGoodwill;
            }

            // Set enemies of allegiance faction to be hostile to player
            List<FactionDef> hostileFactionDefs = allegianceFaction.def.GetModExtension<AlliableFactionExtension>().hostileToFactionTypes;
            foreach (Faction faction in Find.FactionManager.AllFactionsVisible)
            {
                if (hostileFactionDefs.Contains(faction.def))
                {
                    Faction.OfPlayer.SetRelationDirect(faction, FactionRelationKind.Hostile, false);
                    Faction.OfPlayer.RelationWith(faction).baseGoodwill = -100;
                    faction.RelationWith(Faction.OfPlayer).baseGoodwill = -100;
                }
            }
        }

        public static void UpdatePlayerFactionToMousekinOnJoining()
        {
            if (GameComponent_Allegiance.Instance.HasDeclaredAllegiance && Faction.OfPlayer.def.factionIconPath != MousekinDefOf.Mousekin_PlayerFaction_Settlers.factionIconPath)
            {
                Faction.OfPlayer.def = MousekinDefOf.Mousekin_PlayerFaction_Settlers;
            }
        }

        public static void JoinFaction(Faction allegianceFaction)
        {
            GameComponent_Allegiance.Instance.alignedFaction = allegianceFaction;
            AlliableFactionExtension allegianceFactionExtension = allegianceFaction.def.GetModExtension<AlliableFactionExtension>();
            List<Pawn> colonists = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.Where(p => !p.IsSlave && !p.IsPrisoner).ToList();

            // Update the player faction icon, type and description if the player previously started as a non-Mousekin colony
            // (Automatically ignores Mousekin Refugee player faction)
            UpdatePlayerFactionToMousekinOnJoining();

            // Sync third-party faction relations with allegiance faction
            SyncRelationsWithAllegianceFaction(allegianceFaction);

            // Set allegiance faction as ally
            Faction.OfPlayer.SetRelationDirect(allegianceFaction, FactionRelationKind.Ally, false);
            Faction.OfPlayer.RelationWith(allegianceFaction).baseGoodwill = 100;
            allegianceFaction.RelationWith(Faction.OfPlayer).baseGoodwill = 100;

            // Pawns with blacklist pawnkind types and traits should leave the player faction
            List<Tuple<Pawn, string>> quittingColonistsWithReasons = GetQuittingColonistsWithReasons(allegianceFaction);
            List<Pawn> quittingColonists = quittingColonistsWithReasons.Select(x => x.Item1).ToList();
            foreach (Pawn quittingColonist in quittingColonists)
            {
                // Wake the dissidents pawn up (if they're sleeping)
                RestUtility.WakeUp(quittingColonist);
                // Use a custom mental break to make the dissident pawns leave the map
                quittingColonist.mindState.mentalBreaker.TryDoMentalBreak(null, MousekinDefOf.Mousekin_MentalBreak_ExitAfterAllegianceChange);
            }

            // Ideology DLC: Convert all (remaining) player colonists to the chosen faction's ideo
            if (ModsConfig.IdeologyActive) 
            {
                foreach (Pawn colonist in colonists.Where(p => !quittingColonists.Contains(p)).ToList())
                {
                    colonist.ideo.SetIdeo(allegianceFaction.ideos.primaryIdeo);
                }
            }

            // Send a custom letter notifying player they have joined the chosen faction, and describing any consequences
            Find.LetterStack.ReceiveLetter("MousekinRace_Letter_AllegianceSysJoinedFaction".Translate(allegianceFaction.Name), GenerateJoinFactionLetterDesc(allegianceFaction, quittingColonistsWithReasons), LetterDefOf.PositiveEvent, quittingColonists.Count > 0 ? new LookTargets(quittingColonists) : null);

            // Remove any workbench bills for items disallowed by faction allegiance/restriction
            AllegianceSys_Utils.ResetFactionRestrictedCraftingBills();

            // Record the in-game date/time when allegiance was pledged
            GameComponent_Allegiance.Instance.allegiancePledgedTick = Find.TickManager.TicksAbs;

            // Schedule the first random trade caravan from the chosen faction
            GameComponent_Allegiance.Instance.SetNextRandTraderTick();

            // Record the event to the allegiance system log
            GameComponent_Allegiance.Instance.AddLogEntry(AllegianceLogEntryType.JoinedFaction, FactionNameWithDefiniteArticle(allegianceFaction.Name.Colorize(allegianceFaction.Color)));

            // Recommend renaming the player faction
            Find.WindowStack.Add(new Dialog_AllegianceRenamePlayerFaction());
        }

        public static void RecacheDemographicsData()
        {
            GameComponent_Allegiance gameComponent = GameComponent_Allegiance.Instance;
            List<Pawn> colonists = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.Where(p => !p.IsSlave && !p.IsPrisoner).ToList();
            OtherRodentRacesExtension otherRodentRaces = MousekinDefOf.Mousekin.GetModExtension<OtherRodentRacesExtension>();
            List<AlienRace.ThingDef_AlienRace> differentRodentRaces = otherRodentRaces.differentRodentRaces;
            List<AlienRace.ThingDef_AlienRace> hostileRodentRaces = otherRodentRaces.hostileRodentRaces;
            gameComponent.histDemographicsPopulationTotal = colonists.Count;
            gameComponent.histDemographicsPopulationMousekin = colonists.Where(p => p.IsMousekin()).Count();
            gameComponent.histDemographicsPopulationNonMousekinRodentkinds = colonists.Where(p => differentRodentRaces.Contains(p.def) || hostileRodentRaces.Contains(p.def)).Count();
            gameComponent.histDemographicsPopulationOther = gameComponent.histDemographicsPopulationTotal - (gameComponent.histDemographicsPopulationMousekin + gameComponent.histDemographicsPopulationNonMousekinRodentkinds);

            gameComponent.histDemographicsPopulationAgeAdults = colonists.Where(p => p.DevelopmentalStage == DevelopmentalStage.Adult).Count();
            gameComponent.histDemographicsPopulationAgeChildren = colonists.Where(p => p.DevelopmentalStage == DevelopmentalStage.Child).Count();
            gameComponent.histDemographicsPopulationAgeBabies = colonists.Where(p => p.DevelopmentalStage == DevelopmentalStage.Baby || p.DevelopmentalStage == DevelopmentalStage.Newborn).Count();

            gameComponent.histDemographicsPopulationReligiousAffinity.Clear();
            foreach (TraitDegreeData traitDegreeData in MousekinDefOf.Mousekin_TraitSpectrum_Faith.degreeDatas)
            {
                gameComponent.histDemographicsPopulationReligiousAffinity.Add(new ReligiousAffinityPawnCount(traitDegreeData.degree, 0, traitDegreeData.LabelCap));
            }
            List<Pawn> colonistsWithReligiousAffinities = colonists.Where(p => p.story.traits.HasTrait(MousekinDefOf.Mousekin_TraitSpectrum_Faith)).ToList();
            gameComponent.histDemographicsPopulationWithReligiousAffinity = colonistsWithReligiousAffinities.Count();
            foreach (Pawn colonist in colonistsWithReligiousAffinities)
            {
                int traitDegree = colonist.story.traits.GetTrait(MousekinDefOf.Mousekin_TraitSpectrum_Faith).Degree;
                gameComponent.histDemographicsPopulationReligiousAffinity.Find(x => x.degree == traitDegree).pawnsWithTrait++;
            }
            int pawnsWithUnknownReligiousAffinity = colonists.Count - colonistsWithReligiousAffinities.Count;
            gameComponent.histDemographicsPopulationReligiousAffinity.Add(new ReligiousAffinityPawnCount(-99999, pawnsWithUnknownReligiousAffinity, "UnknownLower".Translate().CapitalizeFirst()));
        }

        public static bool IsEnemyBecauseOfAllegiance(Faction a, Faction b)
        {
            if (GameComponent_Allegiance.Instance.alignedFaction is Faction faction && faction.def.GetModExtension<AlliableFactionExtension>() is AlliableFactionExtension alignedFactionExtension)
            {
                return (a.IsPlayer && alignedFactionExtension.hostileToFactionTypes.Contains(b.def)) || (alignedFactionExtension.hostileToFactionTypes.Contains(a.def) && b.IsPlayer);
            }
            return false;
        }

        public static void SetFactionToOpposingAllegiance(Pawn pawn)
        { 
            pawn.SetFaction(GameComponent_Allegiance.Instance.alliableFactions.FirstOrDefault(f => GameComponent_Allegiance.Instance.alignedFaction.def.GetModExtension<AlliableFactionExtension>().hostileToFactionTypes.Contains(f.def)));
        }

        public static List<Tuple<Pawn, string>> GetQuittingColonistsWithReasons(Faction allegianceFaction)
        {
            AlliableFactionExtension alliableFactionExtension = allegianceFaction.def.GetModExtension<AlliableFactionExtension>();
            List<PawnKindDef> quittingPawnKinds = alliableFactionExtension.quittingPawnKinds;
            List<BackstoryTrait> quittingPawnWithTraits = alliableFactionExtension.quittingPawnsWithTraits;
            List<Pawn> tempAllColonists = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.Where(p => !p.IsSlave && !p.IsPrisoner).ToList();
            List<Tuple<Pawn, string>> quittingColonists = new();
            List<Tuple<Pawn, string>> quittingColonistsByPawnKind = new();
            List<Tuple<Pawn, string>> quittingColonistsByTraits = new();

            foreach (Pawn curColonist in tempAllColonists)
            {
                // By pawnkinds
                if (!quittingPawnKinds.NullOrEmpty() && quittingPawnKinds.Contains(curColonist.kindDef))
                {
                    quittingColonistsByPawnKind.Add(new Tuple<Pawn, string>(curColonist, curColonist.kindDef.LabelCap));
                }
                // By traits (with degrees)
                else if (!quittingPawnWithTraits.NullOrEmpty())
                {
                    foreach (BackstoryTrait quittingTrait in quittingPawnWithTraits)
                    {
                        if (curColonist.story.traits.HasTrait(quittingTrait.def, quittingTrait.degree))
                        {
                            quittingColonistsByTraits.Add(new Tuple<Pawn, string>(curColonist, "MousekinRace_AllegianceSys_ViewExtraInfoDialog_Trait".Translate(quittingTrait.def.degreeDatas.Find(tdd => tdd.degree == quittingTrait.degree).LabelCap)));
                            break;
                        }
                    }
                }
            }
            quittingColonistsByPawnKind.OrderByDescending(t => t.Item2).ToList();
            quittingColonistsByTraits.OrderByDescending(t => t.Item2).ToList();

            quittingColonists.AddRange(quittingColonistsByPawnKind);
            quittingColonists.AddRange(quittingColonistsByTraits);

            return quittingColonists;
        }

        public static TaggedString GenerateQuittingColonistsWithReasonsDesc(string preambleTranslationKey, List<Tuple<Pawn, string>> quittingColonistsWithReasons)
        {
            TaggedString output = new();
            if (quittingColonistsWithReasons.Count > 0)
            {
                TaggedString quittingColonistsListString = new();
                Tuple<Pawn, string> lastQuittingColonist = quittingColonistsWithReasons.Last();
                foreach (Tuple<Pawn, string> quittingColonist in quittingColonistsWithReasons)
                {
                    quittingColonistsListString += "- " + quittingColonist.Item1.Name.ToStringShort + (", " + quittingColonist.Item1.story.TitleShortCap).Colorize(ColoredText.SubtleGrayColor) + " (" + quittingColonist.Item2 + ")";
                    
                    if (!quittingColonist.Equals(lastQuittingColonist))
                    {
                        quittingColonistsListString += "\n";
                    }
                }
                output = preambleTranslationKey.Translate(quittingColonistsListString);
            }
            return output;
        }

        public static TaggedString GenerateShatteredEmpireQuestsDisabledDesc()
        {
            TaggedString output = new();
            if (ModsConfig.RoyaltyActive && Faction.OfEmpire != null)
            {
                TaggedString empireNameColored = Faction.OfEmpire.Name.Colorize(Faction.OfEmpire.Color);
                TaggedString empireNameWithArticle = empireNameColored.RawText.IndexOf("DefiniteArticle".Translate(), StringComparison.OrdinalIgnoreCase) >= 0 ? empireNameColored : "DefiniteArticle".Translate().CapitalizeFirst() + " " + empireNameColored;
                output = "MousekinRace_AllegianceSys_ViewExtraInfoDialog_PartEmpireQuestsDisabled".Translate(empireNameWithArticle);
            }
            return output;
        }

        public static void DrawBenefitCostInfoRow(Rect rect, bool invertBackground = false)
        {
            if (invertBackground)
            {
                Widgets.DrawBoxSolid(rect, new Color(0.13f, 0.13f, 0.13f));
            }
            else
            {
                Widgets.DrawMenuSection(rect);
            }
        }

        public static Rect DrawBenefitCostInfoBlock(float displayWidth, Faction allegianceFaction, AllegianceExtraInfoMode mode, bool invertBackground = false)
        {
            AlliableFactionExtension alliableFactionExtension = allegianceFaction.def.GetModExtension<AlliableFactionExtension>();

            float curY = 0f;
            float hyperlinkRowIndent = 4f;
            float hyperlinkRowHeight = 24f;
            float padding = 8f;

            switch (mode)
            {
                case AllegianceExtraInfoMode.Benefits:
                    // Trade price factor
                    if (alliableFactionExtension.tradePriceFactor != 1f)
                    {
                        TaggedString tradePriceFactorText = "MousekinRace_AllegianceSys_ViewExtraInfoDialog_PartTradePriceFactor".Translate(alliableFactionExtension.tradePriceFactor.ToStringPercent());
                        float textBlockHeight_TradePriceFactor = Text.CalcHeight(tradePriceFactorText, displayWidth);
                        Rect rect_TradePriceFactor = new(0, curY, displayWidth, textBlockHeight_TradePriceFactor + 2 * padding);
                        DrawBenefitCostInfoRow(rect_TradePriceFactor, invertBackground);
                        Widgets.Label(new Rect(padding, curY + padding, displayWidth, textBlockHeight_TradePriceFactor), tradePriceFactorText);
                        curY += rect_TradePriceFactor.height + padding;
                    }
                    // Recruitable colonist types
                    if (alliableFactionExtension.recruitableColonistSettings.options.Count > 0)
                    {
                        string recruitableColonists = "";
                        foreach (RecruitableOptions option in alliableFactionExtension.recruitableColonistSettings.options)
                        {
                            recruitableColonists += "- " + option.pawnKind.label.Replace(MousekinDefOf.Mousekin.label, "").Trim().CapitalizeFirst() + "\n";
                        }
                        TaggedString recruitableColonistsText = "MousekinRace_AllegianceSys_ViewExtraInfoDialog_PartRecruitableColonists".Translate(recruitableColonists).Trim();
                        float textBlockHeight_RecruitableColonists = Text.CalcHeight(recruitableColonistsText, displayWidth);
                        Rect rect_RecruitableColonists = new(0, curY, displayWidth, textBlockHeight_RecruitableColonists + 2 * padding);
                        DrawBenefitCostInfoRow(rect_RecruitableColonists, invertBackground);
                        Widgets.Label(new Rect(padding, curY + padding, displayWidth, textBlockHeight_RecruitableColonists), recruitableColonistsText);
                        curY += rect_RecruitableColonists.height + padding;
                    }
                    // Faction-exclusive buildables
                    if (alliableFactionExtension.factionRestrictedBuildableThingDefs != null && alliableFactionExtension.factionRestrictedBuildableThingDefs.Count > 0)
                    {
                        List<ThingDef> buildingsUnlockedThingDefs = alliableFactionExtension.factionRestrictedBuildableThingDefs;
                        TaggedString buildingsUnlockedText = "MousekinRace_AllegianceSys_ViewExtraInfoDialog_PartFactionBuildingsUnlocked".Translate();
                        float textBlockHeight_BuildingsUnlocked = Text.CalcHeight(buildingsUnlockedText, displayWidth);
                        float hyperlinksBlockHeight_BuildingsUnlocked = hyperlinkRowHeight * buildingsUnlockedThingDefs.Count;
                        Rect rect_BuildingsUnlocked = new(0, curY, displayWidth, textBlockHeight_BuildingsUnlocked + hyperlinksBlockHeight_BuildingsUnlocked + 2 * padding);
                        DrawBenefitCostInfoRow(rect_BuildingsUnlocked, invertBackground);
                        Widgets.Label(new Rect(padding, curY + padding, displayWidth, textBlockHeight_BuildingsUnlocked), buildingsUnlockedText);
                        float curY_hyperlinksBuildingsUnlocked = curY + padding + textBlockHeight_BuildingsUnlocked;
                        foreach (ThingDef def in buildingsUnlockedThingDefs)
                        {
                            Dialog_InfoCard.Hyperlink hyperlink = new(def);
                            Rect buildingHyperlinkRect = new(hyperlinkRowIndent, curY_hyperlinksBuildingsUnlocked, displayWidth, hyperlinkRowHeight);
                            Widgets.HyperlinkWithIcon(buildingHyperlinkRect, hyperlink);
                            TooltipHandler.TipRegion(buildingHyperlinkRect, def.DescriptionDetailed);
                            curY_hyperlinksBuildingsUnlocked += hyperlinkRowHeight;
                        }
                        curY += rect_BuildingsUnlocked.height + padding;
                    }
                    // Faction-exclusive craftables
                    if (alliableFactionExtension.factionRestrictedCraftableThingDefs != null && alliableFactionExtension.factionRestrictedCraftableThingDefs.Count > 0)
                    {
                        List<ThingDef> itemsUnlockedThingDefs = alliableFactionExtension.factionRestrictedCraftableThingDefs;
                        TaggedString itemsUnlockedText = "MousekinRace_AllegianceSys_ViewExtraInfoDialog_PartFactionItemsUnlocked".Translate();
                        float textBlockHeight_ItemsUnlocked = Text.CalcHeight(itemsUnlockedText, displayWidth);
                        float hyperlinksBlockHeight_ItemsUnlocked = hyperlinkRowHeight * itemsUnlockedThingDefs.Count;
                        Rect rect_ItemsUnlocked = new(0, curY, displayWidth, textBlockHeight_ItemsUnlocked + hyperlinksBlockHeight_ItemsUnlocked + 2 * padding);
                        DrawBenefitCostInfoRow(rect_ItemsUnlocked, invertBackground);
                        Widgets.Label(new Rect(padding, curY + padding, displayWidth, textBlockHeight_ItemsUnlocked), itemsUnlockedText);
                        float curY_hyperlinksItemsUnlocked = curY + padding + textBlockHeight_ItemsUnlocked;
                        foreach (ThingDef def in itemsUnlockedThingDefs)
                        {
                            Dialog_InfoCard.Hyperlink hyperlink = new(def);
                            Rect itemHyperlinkRect = new(hyperlinkRowIndent, curY_hyperlinksItemsUnlocked, displayWidth, hyperlinkRowHeight);
                            Widgets.HyperlinkWithIcon(itemHyperlinkRect, hyperlink);
                            TooltipHandler.TipRegion(itemHyperlinkRect, def.DescriptionDetailed);
                            curY_hyperlinksItemsUnlocked += hyperlinkRowHeight;
                        }
                        curY += rect_ItemsUnlocked.height + padding;
                    }
                    break;
                case AllegianceExtraInfoMode.Costs:
                    // Faction ideology to be adopted
                    if (ModsConfig.IdeologyActive)
                    {
                        TaggedString factionIdeoText = "MousekinRace_AllegianceSys_ViewExtraInfoDialog_PartIdeoChange".Translate(allegianceFaction.ideos.PrimaryIdeo.ToString());
                        float textBlockHeight_FactionIdeo = Text.CalcHeight(factionIdeoText, displayWidth);
                        Rect rect_FactionIdeo = new(0, curY, displayWidth, textBlockHeight_FactionIdeo + 2 * padding);
                        DrawBenefitCostInfoRow(rect_FactionIdeo, invertBackground);
                        Widgets.Label(new Rect(padding, curY + padding, displayWidth, textBlockHeight_FactionIdeo), factionIdeoText.Colorize(allegianceFaction.ideos.PrimaryIdeo.Color));
                        curY += rect_FactionIdeo.height + padding;
                    }
                    // Faction enemies
                    List<Faction> enemiesOfAllegianceFaction = [.. Find.FactionManager.AllFactionsVisible.Where(f => allegianceFaction.def.GetModExtension<AlliableFactionExtension>().hostileToFactionTypes.Contains(f.def))];
                    if (enemiesOfAllegianceFaction.Count > 0)
                    {
                        // Empty list of faction enemies, to ensure backwards compatibility for translation strings
                        TaggedString enemiesListText = "MousekinRace_AllegianceSys_ViewExtraInfoDialog_PartEnemyFactions".Translate(FactionNameWithDefiniteArticle(allegianceFaction.Name.Colorize(allegianceFaction.Color)), String.Empty).Trim();
                        float textBlockHeight_FactionEnemies = Text.CalcHeight(enemiesListText, displayWidth);
                        float hyperlinksBlockHeight_FactionEnemies = hyperlinkRowHeight * enemiesOfAllegianceFaction.Count;
                        Rect rect_FactionEnemies = new(0, curY, displayWidth, textBlockHeight_FactionEnemies + hyperlinksBlockHeight_FactionEnemies + 2 * padding);
                        DrawBenefitCostInfoRow(rect_FactionEnemies, invertBackground);
                        Widgets.Label(new Rect(padding, curY + padding, displayWidth, textBlockHeight_FactionEnemies), enemiesListText);
                        float curY_hyperlinksFactionEnemies = curY + padding + textBlockHeight_FactionEnemies;
                        foreach (Faction faction in enemiesOfAllegianceFaction)
                        {
                            Dialog_InfoCard.Hyperlink hyperlink = new(faction);
                            Rect itemHyperlinkRect = new(hyperlinkRowIndent, curY_hyperlinksFactionEnemies, displayWidth, hyperlinkRowHeight);
                            Widgets.HyperlinkWithIcon(itemHyperlinkRect, hyperlink, color: faction.Color);
                            TooltipHandler.TipRegion(itemHyperlinkRect, faction.def.Description);
                            curY_hyperlinksFactionEnemies += hyperlinkRowHeight;
                        }
                        curY += rect_FactionEnemies.height + padding;
                    }
                    // Royalty quests disabled
                    if (ModsConfig.RoyaltyActive && Faction.OfEmpire != null)
                    {
                        float textBlockHeight_RoyaltyQuestsDisabled = Text.CalcHeight(GenerateShatteredEmpireQuestsDisabledDesc(), displayWidth);
                        Rect rect_RoyaltyQuestsDisabled = new(0, curY, displayWidth, textBlockHeight_RoyaltyQuestsDisabled + 2 * padding);
                        DrawBenefitCostInfoRow(rect_RoyaltyQuestsDisabled, invertBackground);
                        Widgets.Label(new Rect(padding, curY + padding, displayWidth, textBlockHeight_RoyaltyQuestsDisabled), GenerateShatteredEmpireQuestsDisabledDesc());
                        curY += rect_RoyaltyQuestsDisabled.height + padding;
                    }
                    // Quitting colonists
                    List<Tuple<Pawn, string>> quittingColonists = GetQuittingColonistsWithReasons(allegianceFaction);
                    if (quittingColonists.Count > 0)
                    {
                        TaggedString quittingColonistsText = GenerateQuittingColonistsWithReasonsDesc("MousekinRace_AllegianceSys_ViewExtraInfoDialog_PartQuittingPawns", quittingColonists);
                        float textBlockHeight_QuittingColonists = Text.CalcHeight(quittingColonistsText, displayWidth);
                        Rect rect_QuittingColonists = new(0, curY, displayWidth, textBlockHeight_QuittingColonists + 2 * padding);
                        DrawBenefitCostInfoRow(rect_QuittingColonists, invertBackground);
                        Widgets.Label(new Rect(padding, curY + padding, displayWidth, textBlockHeight_QuittingColonists), quittingColonistsText);
                        curY += rect_QuittingColonists.height + padding;
                    }
                    break;
            }
            return new Rect(0f, 0f, displayWidth, curY);
        }

        public static TaggedString GenerateJoinFactionLetterDesc(Faction allegianceFaction, List<Tuple<Pawn, string>> quittingColonistsWithReasons)
        {
            TaggedString letterBody = new();
            letterBody += "MousekinRace_Letter_AllegianceSysJoinedFactionDesc".Translate(MembershipToFactionLabel(allegianceFaction, true)) + "\n\n";
            
            if (ModsConfig.IdeologyActive) 
            {
                letterBody += "MousekinRace_Letter_AllegianceSysJoinedFactionDesc_PartIdeoChanged".Translate(allegianceFaction.ideos.PrimaryIdeo.ToString().Colorize(allegianceFaction.ideos.PrimaryIdeo.Color)) + "\n\n";
            }

            letterBody += GenerateQuittingColonistsWithReasonsDesc("MousekinRace_Letter_AllegianceSysJoinedFactionDesc_PartQuittingColonists", quittingColonistsWithReasons);

            return letterBody.Trim();
        }

        public static bool AnyColonistsWithShatteredEmpireTitle()
        {          
            List<Pawn> tempAllColonists = PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.Where(p => !p.IsSlave && !p.IsPrisoner).ToList();
            foreach (Pawn pawn in tempAllColonists)
            {
                if (pawn.royalty.HasAnyTitleIn(Faction.OfEmpire))
                { 
                    return true;
                }
            }
            return false;
        }

        public static void ResetFactionRestrictedCraftingBills()
        {
            List <Building_WorkTable> colonistWorktablesWithFactionRestrictedItemBills = new();
            
            foreach (Map map in Find.Maps)
            {
                colonistWorktablesWithFactionRestrictedItemBills.AddRange(map.listerBuildings.AllColonistBuildingsOfType<Building_WorkTable>().Where(worktable => worktable.BillStack.Bills.Where(bill => MousekinDefOf.FactionRestrictedCraftableThingDefs.Contains(bill.recipe.ProducedThingDef)).Count() > 0));
            }
            
            if (GameComponent_Allegiance.Instance.alignedFaction is Faction allegianceFaction)
            {
                List<ThingDef> thingDefsToRemove = MousekinDefOf.FactionRestrictedCraftableThingDefs.Except(allegianceFaction.def.GetModExtension<AlliableFactionExtension>().factionRestrictedCraftableThingDefs).ToList();

                foreach (Building_WorkTable worktable in colonistWorktablesWithFactionRestrictedItemBills)
                {
                    worktable.BillStack.bills.RemoveAll(bill => thingDefsToRemove.Contains(bill.recipe.ProducedThingDef));
                }
            }
            else
            {
                foreach (Building_WorkTable worktable in colonistWorktablesWithFactionRestrictedItemBills) 
                {
                    worktable.BillStack.bills.RemoveAll(bill => MousekinDefOf.FactionRestrictedCraftableThingDefs.Contains(bill.recipe.ProducedThingDef));
                }
            }
        }
        
        public static void GenerateNewColonistsToQueue(float silverToPay, PawnKindDef pawnKind, int reqCount = 1, bool makeFamily = false, PawnKindDef spousePawnKind = null)
        {
            // Get the player-chosen allegiance faction, or default to the Kingdom if not aligned
            Faction alignedFaction = GameComponent_Allegiance.Instance.alignedFaction ?? Find.FactionManager.FirstFactionOfDef(MousekinDefOf.Mousekin_FactionKingdom);
            List<Pawn> pawnsToRecruit = new();  // Placeholder list for new colonists

            // Fetch list of new colonists already in queue (so that we can exclude them from the generation process later)
            List<Pawn> pawnsAlreadyInQueue = new();
            List<RecruitedPawnGroup> pawnGroupsAlreadyInQueue = GameComponent_Allegiance.Instance.recruitedColonistsQueue;
            foreach (RecruitedPawnGroup currentPawnGroup in pawnGroupsAlreadyInQueue)
            {
                pawnsAlreadyInQueue.AddRange(currentPawnGroup.pawns);
            }

            if (makeFamily)
            {
                // Calculate the wife's potential age based on potential children
                int minChildren = 2;
                int maxChildren = 3;
                int childrenToGenerate = Rand.Range(minChildren, maxChildren + 1); // Rand.Range for int is usually max-exclusive
                float minAgeGapBetweenChildren = 1.5f;
                float maxAgeGapBetweenChildren = 3.5f;
                float youngestChildAge = MousekinDefOf.Mousekin.race.lifeStageAges.FirstOrDefault(stage => stage.def.Equals(LifeStageDefOf.HumanlikeChild)).minAge; // Minimum age capable of locomotion
                List<float> childrenAges = new();
                for (int i = 0; i < childrenToGenerate; i++)
                {
                    childrenAges.Add(i == 0 ? youngestChildAge + Rand.Range(0f, 2f) : Rand.Range(minAgeGapBetweenChildren, maxAgeGapBetweenChildren) + childrenAges[i - 1]);
                }
                float oldestChildAge = childrenAges.Last();
                float minAgeOfFirstTimeMother = 20f;
                float maxAgeOfFirstTimeMother = 25f;
                float ageOfMother = Rand.Range(minAgeOfFirstTimeMother, maxAgeOfFirstTimeMother) + oldestChildAge;

                // Generate the required primary pawnkind and their spouse, ensuring that:
                // - the wife is younger than the husband
                // - both spouses are of reasonable parental age
                //
                // (if the Biotech DLC is active, we generate a temporary age that we modify later,
                // so that we don't get grey-haired parents of young children)
                float minAgeDiffBetweenSpouses = 0f;
                float maxAgeDiffBetweenSpouses = 4f;
                float ageDiffBetweenSpouses = Rand.Range(minAgeDiffBetweenSpouses, maxAgeDiffBetweenSpouses);
                float ageOfFather = ageOfMother + ageDiffBetweenSpouses;
                float tmpStartingAge = 25f; // Minimum age for most starting colonist bios, ensures we get good selection of bio choices
                PawnGenerationRequest primaryPawnGenRequest = new PawnGenerationRequest(
                    pawnKind,
                    faction: Faction.OfPlayer,
                    canGeneratePawnRelations: false,
                    colonistRelationChanceFactor: 0f,
                    allowGay: false,
                    allowPregnant: false,
                    allowAddictions: false,
                    relationWithExtraPawnChanceFactor: 0f,
                    fixedBiologicalAge: ModsConfig.BiotechActive ? tmpStartingAge : null,
                    fixedChronologicalAge: ModsConfig.BiotechActive ? tmpStartingAge : null
                );
                Pawn primaryPawn = PawnGenerator.GeneratePawn(primaryPawnGenRequest);
                PawnGenerationRequest spouseGenRequest = new PawnGenerationRequest(
                    spousePawnKind,
                    faction: Faction.OfPlayer,
                    canGeneratePawnRelations: false,
                    colonistRelationChanceFactor: 0f,
                    allowGay: false,
                    allowPregnant: false,
                    allowAddictions: false,
                    relationWithExtraPawnChanceFactor: 0f,
                    fixedBiologicalAge: ModsConfig.BiotechActive ? tmpStartingAge : primaryPawn.ageTracker.AgeBiologicalYearsFloat + (primaryPawn.gender == Gender.Male ? -1 : 1) * ageDiffBetweenSpouses,
                    fixedChronologicalAge: ModsConfig.BiotechActive ? tmpStartingAge : primaryPawn.ageTracker.AgeChronologicalYearsFloat + (primaryPawn.gender == Gender.Male ? -1 : 1) * ageDiffBetweenSpouses,
                    fixedGender: primaryPawn.gender.Opposite()
                );
                Pawn spousePawn = PawnGenerator.GeneratePawn(spouseGenRequest);
                spousePawn.relations.AddDirectRelation(PawnRelationDefOf.Spouse, primaryPawn);
                SpouseRelationUtility.DetermineManAndWomanSpouses(primaryPawn, spousePawn, out Pawn maleSpousePawn, out Pawn femaleSpousePawn);
                if (ModsConfig.BiotechActive)
                {
                    maleSpousePawn.ageTracker.AgeBiologicalTicks = (long) (ageOfFather * 3600000);
                    maleSpousePawn.ageTracker.AgeChronologicalTicks = (long) (ageOfFather * 3600000);
                    femaleSpousePawn.ageTracker.AgeBiologicalTicks = (long)(ageOfMother * 3600000);
                    femaleSpousePawn.ageTracker.AgeChronologicalTicks = (long)(ageOfMother * 3600000);
                }
                SpouseRelationUtility.ChangeNameAfterMarriage(maleSpousePawn, femaleSpousePawn, MarriageNameChange.MansName);

                // Biotech DLC: Generate 2~3 children
                List<Pawn> childPawns = new(); // Placeholder list for any children generated

                if (ModsConfig.BiotechActive)
                {                  
                    string childLastname = (maleSpousePawn.Name as NameTriple).Last;

                    for (int i = 0; i < childrenToGenerate; i++) 
                    {
                        PawnGenerationRequest currentChildGenRequest = new PawnGenerationRequest(
                            MousekinDefOf.MousekinChild,
                            faction: Faction.OfPlayer,
                            canGeneratePawnRelations: false,
                            colonistRelationChanceFactor: 0f,
                            allowGay: false,
                            allowPregnant: false,
                            allowAddictions: false,
                            relationWithExtraPawnChanceFactor: 0f,
                            fixedBiologicalAge: childrenAges[i], 
                            fixedChronologicalAge: childrenAges[i],
                            fixedBirthName: childLastname,
                            developmentalStages: DevelopmentalStage.Child
                        );
                        Pawn currentChild = PawnGenerator.GeneratePawn(currentChildGenRequest);

                        currentChild.relations.AddDirectRelation(PawnRelationDefOf.Parent, maleSpousePawn);
                        currentChild.relations.AddDirectRelation(PawnRelationDefOf.Parent, femaleSpousePawn);
                        ((NameTriple)currentChild.Name).lastInt = childLastname;
                        childPawns.Add(currentChild);
                    }
                }

                pawnsToRecruit.Add(maleSpousePawn);
                pawnsToRecruit.Add(femaleSpousePawn);
                pawnsToRecruit.AddRange(childPawns);
            }
            else 
            {
                // Get a list of living world pawns from the player-chosen allegiance faction
                // (excluding the faction leader and any already-recruited new colonists in the queue),
                // with (any) relatives of existing colonists taking priority
                List<Pawn> alignedFactionWorldPawns = Find.WorldPawns.AllPawnsAlive.Where(p => p.Faction == alignedFaction && p != alignedFaction.leader && !pawnsAlreadyInQueue.Contains(p)).OrderByDescending(p => PawnRelationUtility.GetMostImportantColonyRelative(p) != null).ToList();

                // Downselect to world pawns that match the desired pawnKind
                List<Pawn> candidateWorldPawns = alignedFactionWorldPawns.Where(p => p.kindDef == pawnKind).ToList();

                // Try to grab as many candidate pawns as requested
                pawnsToRecruit.AddRange(candidateWorldPawns.Take(reqCount));

                // Generate additional pawns of pawnKind if required
                if (pawnsToRecruit.Count < reqCount)
                {
                    int additionalPawnsToGenerate = reqCount - pawnsToRecruit.Count;

                    for (int i = 0; i < additionalPawnsToGenerate; i++)
                    {
                        Pawn additionalPawn = PawnGenerator.GeneratePawn(pawnKind, Faction.OfPlayer);
                        pawnsToRecruit.Add(additionalPawn);
                    }
                }
            }

            pawnsToRecruit.SortByDescending(p => p.ageTracker.AgeBiologicalTicks);

            foreach (Pawn pawn in pawnsToRecruit)
            {
                // Save the new colonists as world pawns (if they aren't already)
                if (!Find.WorldPawns.Contains(pawn))
                {
                    // Note: PassToWorld() tends to reassign pawns to a random faction, so we need to
                    // explicitly change their faction back to the player in a subsequent operation
                    Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever);
                }

                // Set the new colonists' faction and ideology to that of the player
                pawn.SetFaction(Faction.OfPlayer);
                if (ModsConfig.IdeologyActive)
                {
                    pawn.ideo.SetIdeo(alignedFaction.ideos.primaryIdeo);
                }
            }

            // Add the new colonist(s) to the queue
            GameComponent_Allegiance.Instance.AddNewColonistsToQueue(pawnsToRecruit, Find.TickManager.TicksGame + GameComponent_Allegiance.requestArrivalDelayTicks);

            // Pay for the new colonist(s)
            int remainingCost = Mathf.RoundToInt(silverToPay);
            List<Thing> silverList = Find.Maps.Where(m => m.IsPlayerHome).SelectMany(m => m.listerThings.ThingsOfDef(ThingDefOf.Silver)
                                    .Where(x => !x.Position.Fogged(x.Map) && (m.areaManager.Home[x.Position] || x.IsInAnyStorage()))).ToList();
            while (remainingCost > 0)
            {
                Thing silver = silverList.First(t => t.stackCount > 0);
                int num = Mathf.Min(remainingCost, silver.stackCount);
                silver.SplitOff(num).Destroy();
                remainingCost -= num;
            }

            GameComponent_Allegiance.Instance.RecacheAvailableSilver();

            // Notify the player
            Messages.Message("MousekinRace_MessageNewColonistsWillArrive".Translate(pawnsToRecruit.Count(), "PeriodDays".Translate(GameComponent_Allegiance.requestArrivalDelayDays)), MessageTypeDefOf.PositiveEvent, false);

            // Increment historical stats
            GameComponent_Allegiance.Instance.histNewColonistsInvited += pawnsToRecruit.Count();

            // Record the event to the allegiance system log
            TaggedString pawnKindLabel = reqCount > 1 ? pawnKind.labelPlural.CapitalizeFirst() : pawnKind.LabelCap;
            TaggedString logData = reqCount.ToString() + "x " + pawnKindLabel.Replace(MousekinDefOf.Mousekin.label, "").Trim().CapitalizeFirst() + (makeFamily ? "MousekinRace_AllegianceSys_Log_NewColonistsFamilySuffix".Translate() : null); 
            GameComponent_Allegiance.Instance.AddLogEntry(AllegianceLogEntryType.NewColonists, logData);
        }

        public static void SpawnNewColonists(List<Pawn> newColonistPawns)
        {
            // Get the map to spawn the new colonist(s) on
            // - First preference is to look for the first player colony map with a town square
            //   (todo - handle multiple player colony maps, each of which may have their own town squares)
            // - Fallback to look for the first player colony map with a church altar
            //   (handles the use case where an unaligned player is recruiting clergy from the altar)
            Map newColonistsSpawnMap = GameComponent_Allegiance.Instance.townSquares?.FirstOrDefault()?.Map ?? Find.Maps.FirstOrDefault(x => x.listerBuildings.ColonistsHaveBuilding(MousekinDefOf.Mousekin_ChurchAltar));

            if (newColonistsSpawnMap == null)
            {
                Log.Error("Mousekin Race :: Could not spawn new colonists: no map containing town square or church atlar found");
                return;
            }

            // Find a random accessible cell for the map
            CellFinder.TryFindRandomEdgeCellWith((IntVec3 c) => newColonistsSpawnMap.reachability.CanReachColony(c) && !c.Fogged(newColonistsSpawnMap), newColonistsSpawnMap, CellFinder.EdgeRoadChance_Neutral, out IntVec3 recruiteeEntryCell);

            // Spawn the recruitees
            TaggedString newRecruits = new TaggedString();
            foreach (Pawn pawn in newColonistPawns) 
            {
                newRecruits += "\n- "+ pawn.NameFullColored + ", " + pawn.story.TitleShort;
                GenSpawn.Spawn(pawn, CellFinder.RandomClosewalkCellNear(recruiteeEntryCell, newColonistsSpawnMap, 3), newColonistsSpawnMap);
            }

            // Notify the player of the new colonists
            Find.LetterStack.ReceiveLetter("MousekinRace_Letter_AllegianceSysNewColonists".Translate(), "MousekinRace_Letter_AllegianceSysNewColonistsDesc".Translate(newRecruits), LetterDefOf.PositiveEvent, new LookTargets(newColonistPawns));
        }

        public static void SpawnTradeCaravanFromAllegianceFaction(TraderKindDef specificTraderKind = null)
        {
            IncidentDef incidentDef = IncidentDefOf.TraderCaravanArrival;
            // todo - handle multiple player maps (currently defaults to first player colony map with town square)
            Map targetMap = GameComponent_Allegiance.Instance.townSquares.FirstOrDefault().Map;
            IncidentParms incidentParms = StorytellerUtility.DefaultParmsNow(incidentDef.category, targetMap);
            incidentParms.faction = GameComponent_Allegiance.Instance.alignedFaction;
            incidentParms.traderKind = specificTraderKind ?? GameComponent_Allegiance.Instance.alignedFaction.def.caravanTraderKinds.RandomElement();
            if (incidentDef.Worker.CanFireNowSub(incidentParms))
            {
                incidentParms.forced = true;
                incidentDef.Worker.TryExecuteWorker(incidentParms);
            }
        }

        public static bool MapHasHostiles(Map map)
        {
            foreach (IAttackTarget item in map.attackTargetsCache.TargetsHostileToColony)
            {
                if (GenHostility.IsActiveThreatToPlayer(item))
                {
                    return true;
                }
            }
            return false;
        }

        public static void SpawnMilitaryAidFromAllegianceFaction()
        { 
            IncidentDef incidentDef = IncidentDefOf.RaidFriendly;
            // todo - handle multiple player maps (currently defaults to first player colony map with hostile pawns)
            Map targetMap = Find.Maps.Where(m => m.uniqueID == GameComponent_Allegiance.Instance.militaryAidTargetMapID).FirstOrDefault();
            IncidentParms incidentParms = StorytellerUtility.DefaultParmsNow(incidentDef.category, targetMap);
            incidentParms.faction = GameComponent_Allegiance.Instance.alignedFaction;
            incidentParms.points = GameComponent_Allegiance.Instance.militaryAidThreatPointSize;
            incidentParms.raidArrivalMode = PawnsArrivalModeDefOf.EdgeWalkIn;
            incidentParms.forced = true;
            incidentDef.Worker.TryExecuteWorker(incidentParms);
        }
    }
}

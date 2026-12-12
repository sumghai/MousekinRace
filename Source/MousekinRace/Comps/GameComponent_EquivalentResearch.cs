using Verse;

namespace MousekinRace
{
    public class GameComponent_EquivalentResearch : GameComponent
    {
        public static GameComponent_EquivalentResearch Instance;

        public GameComponent_EquivalentResearch()
        {
            Instance = this;
        }

        public GameComponent_EquivalentResearch(Game game)
        {
            Instance = this;
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            AutoCompleteLinkedResearch();
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            AutoCompleteLinkedResearch();
        }

        public static void AutoCompleteLinkedResearch()
        { 
            // Automatically complete any linked research project on game load
            foreach (ResearchProjectDef research in DefDatabase<ResearchProjectDef>.AllDefs)
            {
                if (research.IsFinished)
                { 
                    Utils.CompleteEquivalentResearch(research);
                }
}
        }
    }
}

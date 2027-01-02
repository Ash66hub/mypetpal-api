namespace mypetpal.Data.Content.Stories
{
    /// <summary>
    /// Stage 2. Keep in step with worlds/beach/beach-story.ts in the UI. New steps only ever go on
    /// the end, so saved progress stays valid.
    /// </summary>
    public static class BeachStory
    {
        public static readonly StoryDefinition Definition = new("beach",
        [
            new("NotStarted"),
            new("MetPepper"),
            new("CollectingShells"),
            new("ShellsReturned") { Takes = [new("seashell", 5)], Gives = [new("tide-chart")] },
            new("HeardTale"),
            new("HasKey") { Gives = [new("lighthouse-key")] },
            new("HasBottle") { Gives = [new("message-bottle")] },
            new("ReadLetter") { Takes = [new("message-bottle")], Gives = [new("map-piece")] },
            new("HasPiece2") { Gives = [new("map-piece")] },
            new("HasPiece3") { Gives = [new("map-piece")] },
            new("HasTreasureMap") { Takes = [new("map-piece", 3)], Gives = [new("treasure-map")] },
            new("SearchingForPinch"),
            new("FoundPinch"),
            new("HasShovel") { Gives = [new("shovel")] },
            new("HasLens") { Gives = [new("lighthouse-lens")] },
            new("LensReturned") { Takes = [new("lighthouse-lens")] },
            new("LighthouseRepaired") { Takes = [new("driftwood", 15)], MinLevel = 10 },
            new("LighthouseLit"),
            new("Departed")
        ]);
    }
}

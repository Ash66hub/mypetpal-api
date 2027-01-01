namespace mypetpal.Data.Content.Stories
{
    /// <summary>Stage 1. Keep in step with worlds/meadow/meadow-story.ts in the UI.</summary>
    public static class MeadowStory
    {
        public static readonly StoryDefinition Definition = new("meadow",
        [
            new("NotStarted"),
            new("SearchingForRing"),
            new("HasRing") { Gives = [new("ring")] },
            new("RingReturned") { Takes = [new("ring")] },
            new("HasMap") { Gives = [new("borrowed-map")] },
            new("MapDelivered") { Takes = [new("borrowed-map")] },
            new("NeedsTreat"),
            new("HasTreat") { Gives = [new("special-treat")] },
            new("HasManual") { Takes = [new("special-treat")], Gives = [new("boat-manual")] },
            new("BoatBuilt") { Takes = [new("wood", 25)], Gives = [new("boat")], MinLevel = 5 },
            new("Crossed")
        ]);
    }
}

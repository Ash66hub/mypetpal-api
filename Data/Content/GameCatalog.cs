using mypetpal.Data.Content.Stories;

namespace mypetpal.Data.Content
{
    /// <summary>The game's actual content. Add new items and stories here.</summary>
    public static class GameCatalog
    {
        public static GameContent Create() => new(
            items:
            [
                new("wood", MaxQuantity: 99, IsCollectable: true),
                new("ring"),
                new("borrowed-map"),
                new("special-treat"),
                new("boat-manual"),
                new("boat"),
                new("seashell", MaxQuantity: 99, IsCollectable: true),
                new("tide-chart"),
                new("lighthouse-key"),
                new("driftwood", MaxQuantity: 99, IsCollectable: true),
                new("message-bottle"),
                new("map-piece", MaxQuantity: 3),
                new("treasure-map"),
                new("shovel"),
                new("lighthouse-lens")
            ],
            // In the order they're played
            stories:
            [
                MeadowStory.Definition,
                BeachStory.Definition
            ]);
    }
}

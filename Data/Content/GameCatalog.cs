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
                new("boat")
            ],
            // In the order they're played
            stories:
            [
                MeadowStory.Definition
            ]);
    }
}

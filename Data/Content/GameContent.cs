namespace mypetpal.Data.Content
{
    /// <summary>Something that can be in a player's bag, in any world.</summary>
    /// <param name="IsCollectable">Can be picked up in the world, rather than only given by a story.</param>
    public record ItemDefinition(string Id, int MaxQuantity = 1, bool IsCollectable = false);

    public record ItemAmount(string ItemId, int Quantity = 1);

    /// <summary>A point in a story, and what reaching it takes and gives.</summary>
    public record StoryStepDefinition(string Id)
    {
        public IReadOnlyList<ItemAmount> Takes { get; init; } = [];
        public IReadOnlyList<ItemAmount> Gives { get; init; } = [];
        public int MinLevel { get; init; } = 1;
    }

    /// <summary>A story's steps in order. Players start at the first and move one at a time.</summary>
    public record StoryDefinition(string Id, IReadOnlyList<StoryStepDefinition> Steps)
    {
        /// <summary>The position of a step, or -1 if the story has no such step.</summary>
        public int IndexOf(string stepId)
        {
            for (var i = 0; i < Steps.Count; i++)
            {
                if (Steps[i].Id == stepId) return i;
            }
            return -1;
        }
    }

    /// <summary>
    /// Every item and story in the game. The rules live here so the API can enforce them; the words,
    /// art and maps live in the UI, under game/worlds. Ids and rules have to match between the two.
    /// </summary>
    public class GameContent
    {
        private readonly Dictionary<string, ItemDefinition> _items;
        private readonly Dictionary<string, StoryDefinition> _stories;

        public GameContent(IEnumerable<ItemDefinition> items, IEnumerable<StoryDefinition> stories)
        {
            // ToDictionary also rejects duplicate ids
            _items = items.ToDictionary(item => item.Id);
            Stories = stories.ToList();
            _stories = Stories.ToDictionary(story => story.Id);

            foreach (var story in Stories)
            {
                Validate(story);
            }
        }

        /// <summary>Every story, in the order they're played.</summary>
        public IReadOnlyList<StoryDefinition> Stories { get; }

        public ItemDefinition? FindItem(string itemId) => _items.GetValueOrDefault(itemId);

        public StoryDefinition? FindStory(string storyId) => _stories.GetValueOrDefault(storyId);

        private void Validate(StoryDefinition story)
        {
            if (story.Steps.Count == 0)
            {
                throw new ArgumentException($"Story '{story.Id}' has no steps.");
            }
            if (story.Steps.DistinctBy(step => step.Id).Count() != story.Steps.Count)
            {
                throw new ArgumentException($"Story '{story.Id}' has two steps with the same id.");
            }
            foreach (var amount in story.Steps.SelectMany(step => step.Takes.Concat(step.Gives)))
            {
                if (!_items.ContainsKey(amount.ItemId) || amount.Quantity < 1)
                {
                    throw new ArgumentException($"Story '{story.Id}' uses an invalid amount of '{amount.ItemId}'.");
                }
            }
        }
    }
}

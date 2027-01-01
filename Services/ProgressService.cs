using Microsoft.EntityFrameworkCore;
using mypetpal.Data.Content;
using mypetpal.dbContext;
using mypetpal.Models;
using mypetpal.Services.Contracts;

namespace mypetpal.Services
{
    public class ProgressService : IProgressService
    {
        private const int MaxAttempts = 3;

        private readonly ApplicationDbContext _context;
        private readonly GameContent _content;

        public ProgressService(ApplicationDbContext context, GameContent content)
        {
            _context = context;
            _content = content;
        }

        public async Task<GameProgress> GetAsync(long userId)
        {
            var stories = await _context.StoryProgress.AsNoTracking()
                .Where(p => p.UserId == userId)
                .ToDictionaryAsync(p => p.StoryId, p => p.StepId);
            var bag = await _context.BagItems.AsNoTracking()
                .Where(i => i.UserId == userId && i.Quantity > 0)
                .ToDictionaryAsync(i => i.ItemId, i => i.Quantity);
            return new GameProgress(stories, bag);
        }

        public async Task<GameProgress> AdvanceStoryAsync(long userId, string storyId, string stepId)
        {
            var story = _content.FindStory(storyId)
                ?? throw new KeyNotFoundException("Unknown story.");
            var target = story.IndexOf(stepId);
            if (target < 0)
            {
                throw new KeyNotFoundException("Unknown story step.");
            }

            await SaveWithRetryAsync(() => ApplyStepAsync(userId, story, target));
            return await GetAsync(userId);
        }

        public async Task<GameProgress> CollectItemAsync(long userId, string itemId, string? requestId = null)
        {
            var item = _content.FindItem(itemId);
            if (item is not { IsCollectable: true })
            {
                throw new KeyNotFoundException("Unknown item.");
            }

            await SaveWithRetryAsync(async () =>
            {
                var bag = await LoadBagAsync(userId);
                if (requestId != null && bag.GetValueOrDefault(itemId)?.LastRequestId == requestId)
                {
                    return;
                }
                Give(bag, userId, new ItemAmount(itemId));
                bag[itemId].LastRequestId = requestId;
            });
            return await GetAsync(userId);
        }

        public async Task<GameProgress> ResetLatestStoryAsync(long userId, string? expectedStoryId = null)
        {
            await SaveWithRetryAsync(async () =>
            {
                var started = await _context.StoryProgress
                    .Where(p => p.UserId == userId)
                    .ToDictionaryAsync(p => p.StoryId);
                var story = _content.Stories.LastOrDefault(s => started.ContainsKey(s.Id));
                if (story == null || (expectedStoryId != null && story.Id != expectedStoryId))
                {
                    return;
                }

                var progress = started[story.Id];
                UndoStory(await LoadBagAsync(userId), story, story.IndexOf(progress.StepId));
                _context.StoryProgress.Remove(progress);
            });
            return await GetAsync(userId);
        }

        private void UndoStory(Dictionary<string, BagItem> bag, StoryDefinition story, int reached)
        {
            foreach (var held in bag.Values)
            {
                var item = _content.FindItem(held.ItemId);
                if (item == null)
                {
                    continue;
                }
                if (item.IsCollectable)
                {
                    // There's no telling which of these were found for this story, but they can be found again
                    if (story.Steps.Any(step => step.Takes.Any(a => a.ItemId == item.Id)))
                    {
                        held.Quantity = 0;
                    }
                    continue;
                }

                var gained = story.Steps.Take(reached + 1).Sum(step =>
                    QuantityOf(step.Gives, item.Id) - QuantityOf(step.Takes, item.Id));
                held.Quantity = Math.Clamp(held.Quantity - gained, 0, item.MaxQuantity);
            }
        }

        private static int QuantityOf(IEnumerable<ItemAmount> amounts, string itemId) =>
            amounts.Where(a => a.ItemId == itemId).Sum(a => a.Quantity);

        private async Task ApplyStepAsync(long userId, StoryDefinition story, int target)
        {
            var progress = await _context.StoryProgress
                .FirstOrDefaultAsync(p => p.UserId == userId && p.StoryId == story.Id);
            var current = progress == null ? 0 : story.IndexOf(progress.StepId);
            if (current < 0)
            {
                throw new InvalidOperationException("Your progress in this story can't be read.");
            }
            if (target <= current)
            {
                return;
            }
            if (target > current + 1)
            {
                throw new InvalidOperationException("You haven't got that far in the story yet.");
            }

            var step = story.Steps[target];
            await RequireLevelAsync(userId, step.MinLevel);
            var bag = await LoadBagAsync(userId);
            foreach (var amount in step.Takes)
            {
                Take(bag, amount);
            }
            foreach (var amount in step.Gives)
            {
                Give(bag, userId, amount);
            }

            if (progress == null)
            {
                progress = new StoryProgress { UserId = userId, StoryId = story.Id };
                _context.StoryProgress.Add(progress);
            }
            progress.StepId = step.Id;
        }

        private async Task RequireLevelAsync(long userId, int minLevel)
        {
            if (minLevel <= 1)
            {
                return;
            }
            var experience = await _context.Users
                .Where(u => u.UserId == userId)
                .Select(u => u.TotalExperience)
                .FirstOrDefaultAsync();
            if (User.CalculateLevel(experience) < minLevel)
            {
                throw new InvalidOperationException($"You need to be level {minLevel} for that.");
            }
        }

        private Task<Dictionary<string, BagItem>> LoadBagAsync(long userId) =>
            _context.BagItems.Where(i => i.UserId == userId).ToDictionaryAsync(i => i.ItemId);

        private static void Take(Dictionary<string, BagItem> bag, ItemAmount amount)
        {
            if (!bag.TryGetValue(amount.ItemId, out var held) || held.Quantity < amount.Quantity)
            {
                throw new InvalidOperationException("You don't have everything you need for that.");
            }
            held.Quantity -= amount.Quantity;
        }

        private void Give(Dictionary<string, BagItem> bag, long userId, ItemAmount amount)
        {
            if (!bag.TryGetValue(amount.ItemId, out var held))
            {
                held = new BagItem { UserId = userId, ItemId = amount.ItemId };
                bag.Add(amount.ItemId, held);
                _context.BagItems.Add(held);
            }
            var max = _content.FindItem(amount.ItemId)!.MaxQuantity;
            held.Quantity = Math.Min(max, held.Quantity + amount.Quantity);
        }

        /// <summary>
        /// Makes a change and saves it. If another request (say, from a second tab) changed the same
        /// rows in the meantime, starts again from what's now stored, so neither change is lost.
        /// </summary>
        private async Task SaveWithRetryAsync(Func<Task> change)
        {
            for (var attempt = 1; ; attempt++)
            {
                await change();
                try
                {
                    await _context.SaveChangesAsync();
                    return;
                }
                catch (DbUpdateException) when (attempt < MaxAttempts)
                {
                    // Either a concurrency conflict or both requests adding the same row
                    _context.ChangeTracker.Clear();
                }
            }
        }
    }
}

using System.Collections.Generic;

namespace Lorekeeper.Core.World
{
    public sealed class GameActionResult
    {
        private GameActionResult(bool success, string message)
        {
            Success = success;
            Message = message;
        }

        public bool Success { get; }

        /// <summary>Plain-language result; it goes back to the model as the tool result.</summary>
        public string Message { get; }

        public static GameActionResult Ok(string message) => new GameActionResult(true, message);

        public static GameActionResult Fail(string message) => new GameActionResult(false, message);
    }

    /// <summary>
    /// Port to the game state. Core and the tools depend on this interface only;
    /// Unity, tests and evals plug in their own implementation.
    /// </summary>
    public interface IGameWorld
    {
        WorldCatalog Catalog { get; }

        IReadOnlyCollection<string> PlayerInventory { get; }

        IReadOnlyCollection<string> ActiveQuests { get; }

        IReadOnlyCollection<string> StockOf(string npcId);

        GameActionResult GiveItem(string npcId, string itemId);

        GameActionResult StartQuest(string npcId, string questId);
    }
}

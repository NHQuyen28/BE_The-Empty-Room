using System.Threading.Tasks;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Interfaces
{
    public interface IGameSaveService
    {
        Task<GameSave?> GetSaveByIdAsync(string saveId);
        Task<IEnumerable<GameSave>> GetSavesByHostIdAsync(string hostId);
        Task CreateSaveAsync(GameSave gameSave);
        Task<bool> UpdateSaveAsync(string saveId, GameSave updatedSave);
        Task<bool> DeleteSaveAsync(string saveId);
    }
}
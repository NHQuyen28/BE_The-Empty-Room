using Microsoft.Extensions.Configuration;
using MongoDB.Driver;
using System.Collections.Generic;
using System.Threading.Tasks;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Services
{
    public class GameSaveService : IGameSaveService
    {
        private readonly IMongoCollection<GameSave> _gameSaves;

        public GameSaveService(IConfiguration config)
        {
            var mongoClient = new MongoClient(config["MongoDbSettings:ConnectionString"]);
            var mongoDatabase = mongoClient.GetDatabase(config["MongoDbSettings:DatabaseName"]);
            
            _gameSaves = mongoDatabase.GetCollection<GameSave>("GameSaves");
        }

        public async Task<GameSave?> GetSaveByIdAsync(string saveId) =>
            await _gameSaves.Find(x => x.SaveID == saveId).FirstOrDefaultAsync();

        public async Task<IEnumerable<GameSave>> GetSavesByHostIdAsync(string hostId) =>
            await _gameSaves.Find(x => x.HostID == hostId).ToListAsync();

        public async Task CreateSaveAsync(GameSave gameSave) =>
            await _gameSaves.InsertOneAsync(gameSave);

        public async Task<bool> UpdateSaveAsync(string saveId, GameSave updatedSave)
        {
            var result = await _gameSaves.ReplaceOneAsync(x => x.SaveID == saveId, updatedSave);
            return result.ModifiedCount > 0;
        }

        public async Task<bool> DeleteSaveAsync(string saveId)
        {
            var result = await _gameSaves.DeleteOneAsync(x => x.SaveID == saveId);
            return result.DeletedCount > 0;
        }
    }
}
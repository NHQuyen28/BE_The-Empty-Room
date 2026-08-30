using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System.Collections.Generic;

namespace TheEmptyRoom.Infrastructure.Models
{
    public class GameSave
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string? Id { get; set; }

        [BsonElement("SaveID")]
        public string SaveID { get; set; } = null!;

        [BsonElement("HostID")]
        public string HostID { get; set; } = null!;

        [BsonElement("SavedLevel")]
        public string SavedLevel { get; set; } = null!;

        [BsonElement("LobbyItems")]
        public List<string> LobbyItems { get; set; } = new List<string>();
    }
}
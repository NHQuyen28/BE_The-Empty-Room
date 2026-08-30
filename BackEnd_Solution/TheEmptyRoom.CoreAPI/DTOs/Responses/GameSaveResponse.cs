using System.Collections.Generic;

namespace TheEmptyRoom.CoreAPI.DTOs.Responses
{
    public class GameSaveResponse
    {
        public string SaveID { get; set; } = null!;
        public string HostID { get; set; } = null!;
        public string SavedLevel { get; set; } = null!;
        public List<string> LobbyItems { get; set; } = new List<string>();
    }
}
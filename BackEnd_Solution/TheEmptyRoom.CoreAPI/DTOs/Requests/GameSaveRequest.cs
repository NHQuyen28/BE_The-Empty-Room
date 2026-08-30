using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests
{
    public class GameSaveRequest
    {
        [Required(ErrorMessage = "SaveID is required")]
        public string SaveID { get; set; } = null!;

        [Required(ErrorMessage = "SavedLevel is required")]
        public string SavedLevel { get; set; } = null!;

        public List<string> LobbyItems { get; set; } = new List<string>();
    }
}
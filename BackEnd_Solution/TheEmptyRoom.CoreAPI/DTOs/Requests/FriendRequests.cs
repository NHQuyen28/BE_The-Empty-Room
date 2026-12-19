using System.ComponentModel.DataAnnotations;

namespace TheEmptyRoom.CoreAPI.DTOs.Requests;

public class SendFriendRequestDto
{
    [StringLength(64)]
    public string? TargetUserId { get; set; }

    [StringLength(64)]
    public string? TargetUsername { get; set; }
}


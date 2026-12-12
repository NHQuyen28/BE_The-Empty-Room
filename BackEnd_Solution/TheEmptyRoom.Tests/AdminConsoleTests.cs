using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using TheEmptyRoom.CoreAPI.Controllers;
using TheEmptyRoom.CoreAPI.DTOs.Requests;
using TheEmptyRoom.CoreAPI.DTOs.Responses;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;
using Xunit;

namespace TheEmptyRoom.Tests;

public class AdminConsoleTests
{
    private readonly Mock<IAdminDashboardService> _dashboardServiceMock;
    private readonly Mock<IUserRepository> _userRepoMock;
    private readonly Mock<IPaymentRepository> _paymentRepoMock;
    private readonly Mock<ISkinRepository> _skinRepoMock;
    private readonly Mock<IFileStorageService> _fileStorageMock;

    private readonly AdminDashboardController _dashboardController;
    private readonly AdminUsersController _usersController;
    private readonly AdminStoreController _storeController;
    private readonly UploadController _uploadController;

    public AdminConsoleTests()
    {
        _dashboardServiceMock = new Mock<IAdminDashboardService>();
        _userRepoMock = new Mock<IUserRepository>();
        _paymentRepoMock = new Mock<IPaymentRepository>();
        _skinRepoMock = new Mock<ISkinRepository>();
        _fileStorageMock = new Mock<IFileStorageService>();

        _dashboardController = new AdminDashboardController(_dashboardServiceMock.Object);
        _usersController = new AdminUsersController(_userRepoMock.Object, _paymentRepoMock.Object);
        _storeController = new AdminStoreController(_skinRepoMock.Object, _paymentRepoMock.Object);
        _uploadController = new UploadController(_fileStorageMock.Object);

        var adminClaims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "6a85ed0bfe74d50891c427be"),
            new(ClaimTypes.Name, "AdminUser"),
            new(ClaimTypes.Role, "admin")
        };
        var identity = new ClaimsIdentity(adminClaims, "TestAuth");
        var claimsPrincipal = new ClaimsPrincipal(identity);

        var httpContext = new DefaultHttpContext { User = claimsPrincipal };

        _dashboardController.ControllerContext = new ControllerContext { HttpContext = httpContext };
        _usersController.ControllerContext = new ControllerContext { HttpContext = httpContext };
        _storeController.ControllerContext = new ControllerContext { HttpContext = httpContext };
        _uploadController.ControllerContext = new ControllerContext { HttpContext = httpContext };
    }

    #region 1. Admin Dashboard Tests

    [Fact]
    public async Task GetKpis_ReturnsCalculatedMetricsSuccessfully()
    {
        // Arrange
        var mockKpi = new DashboardKpisModel
        {
            TotalRevenue = 500000,
            TotalUsers = 100,
            PayingUsersCount = 10,
            Arppu = 50000,
            PayingRate = 10.0,
            OrderStats = new OrderStatusCountModel
            {
                Total = 15,
                Success = 10,
                Pending = 3,
                Cancel = 2
            }
        };

        _dashboardServiceMock.Setup(s => s.GetKpisAsync()).ReturnsAsync(mockKpi);

        // Act
        var result = await _dashboardController.GetKpis();

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<DashboardKpisResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.NotNull(response.Data);
        Assert.Equal(500000, response.Data.TotalRevenue);
        Assert.Equal(100, response.Data.TotalUsers);
        Assert.Equal(10, response.Data.PayingUsersCount);
        Assert.Equal(50000, response.Data.Arppu);
        Assert.Equal(10, response.Data.OrderStats.Success);
    }

    [Fact]
    public async Task GetCharts_Returns7DaysData()
    {
        // Arrange
        var mockChart = new DashboardChartsModel
        {
            DailyData = new List<DailyChartPointModel>
            {
                new() { Date = "2026-11-20", Revenue = 100000, NewUsers = 5 },
                new() { Date = "2026-11-21", Revenue = 150000, NewUsers = 8 }
            }
        };

        _dashboardServiceMock.Setup(s => s.GetChartsAsync(7)).ReturnsAsync(mockChart);

        // Act
        var result = await _dashboardController.GetCharts();

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<DashboardChartsResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal(2, response.Data!.DailyData.Count);
        Assert.Equal(100000, response.Data.DailyData[0].Revenue);
    }

    [Fact]
    public async Task GetActivities_CombinesAndReturnsRecentActivities()
    {
        // Arrange
        var mockActivities = new List<RecentActivityModel>
        {
            new()
            {
                Id = "act1",
                Type = "order",
                Actor = "survivor_alex",
                Action = "Mua skin SKIN_PRIME_GOLD",
                Amount = 99000,
                StatusType = "success",
                Timestamp = DateTime.UtcNow
            }
        };

        _dashboardServiceMock.Setup(s => s.GetActivitiesAsync(10)).ReturnsAsync(mockActivities);

        // Act
        var result = await _dashboardController.GetActivities(10);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<List<RecentActivityResponse>>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Single(response.Data!);
        Assert.Equal("survivor_alex", response.Data[0].Actor);
        Assert.Equal(99000, response.Data[0].Amount);
    }

    #endregion

    #region 2. Admin Users Tests

    [Fact]
    public async Task GetUsers_ReturnsPaginatedList()
    {
        // Arrange
        var mockUsers = new List<User>
        {
            new() { Id = "u1", Username = "user1", Email = "u1@ter.com", Status = "ACTIVE" },
            new() { Id = "u2", Username = "user2", Email = "u2@ter.com", Status = "ACTIVE" }
        };

        _userRepoMock.Setup(r => r.GetUsersAsync(1, 10, null, null))
            .ReturnsAsync((mockUsers, 2));

        // Act
        var result = await _usersController.GetUsers(1, 10, null, null);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<PagedResponse<UserResponse>>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal(2, response.Data!.TotalItems);
        Assert.Equal(2, response.Data.Items.Count);
    }

    [Fact]
    public async Task GetUserById_WhenExists_ReturnsUserDetailsWithOrders()
    {
        // Arrange
        var userId = "6a85ed0bfe74d50891c427be";
        var user = new User
        {
            Id = userId,
            Username = "alex_investigator",
            Email = "alex@ter.com",
            OwnedItemKeys = new List<string> { "SKIN_PRIME_GOLD" },
            TotalSpent = 99000
        };

        var payments = new List<Payment>
        {
            new()
            {
                Id = "p1",
                OrderCode = 123456,
                UserId = userId,
                ItemKey = "SKIN_PRIME_GOLD",
                Amount = 99000,
                Status = "success"
            }
        };

        _userRepoMock.Setup(r => r.GetByIdAsync(userId)).ReturnsAsync(user);
        _paymentRepoMock.Setup(r => r.GetByUserIdAsync(userId)).ReturnsAsync(payments);

        // Act
        var result = await _usersController.GetUserById(userId);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<AdminUserDetailsResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal("alex_investigator", response.Data!.User.Username);
        Assert.Single(response.Data.Orders);
        Assert.Equal(123456, response.Data.Orders[0].OrderCode);
    }

    [Fact]
    public async Task BanUser_WithTemporaryDuration_SetsBannedAndCalculatesBannedUntil()
    {
        // Arrange
        var userId = "user_to_ban";
        var user = new User
        {
            Id = userId,
            Username = "griefer_99",
            Email = "griefer@ter.com",
            Status = "ACTIVE"
        };

        _userRepoMock.Setup(r => r.GetByIdAsync(userId)).ReturnsAsync(user);
        _userRepoMock.Setup(r => r.BanUserAndRevokeSessionsAsync(userId, It.IsAny<UserBanInfo>()))
            .ReturnsAsync((string _, UserBanInfo info) =>
            {
                user.Status = "BANNED";
                user.BanInfo = info;
                user.IsWebOnline = false;
                user.IsGameOnline = false;
                return user;
            });

        var request = new BanUserRequest
        {
            Reason = "Sử dụng mã hack tốc độ",
            Duration = "7d",
            Note = "Ghi chú từ admin trực ca"
        };

        // Act
        var result = await _usersController.BanUser(userId, request);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<UserResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal("BANNED", response.Data!.Status);
        Assert.NotNull(response.Data.BanInfo);
        Assert.Equal("Sử dụng mã hack tốc độ", response.Data.BanInfo.Reason);
        Assert.Equal("7d", response.Data.BanInfo.Duration);
        Assert.Equal("7 Ngày", response.Data.BanInfo.DurationText);
        Assert.NotNull(response.Data.BanInfo.BannedUntil);
    }

    [Fact]
    public async Task BanUser_WithPermanentDuration_SetsPermanentBan()
    {
        // Arrange
        var userId = "user_perm_ban";
        var user = new User { Id = userId, Username = "cheater", Status = "ACTIVE" };

        _userRepoMock.Setup(r => r.GetByIdAsync(userId)).ReturnsAsync(user);
        _userRepoMock.Setup(r => r.BanUserAndRevokeSessionsAsync(userId, It.IsAny<UserBanInfo>()))
            .ReturnsAsync((string _, UserBanInfo info) =>
            {
                user.Status = "BANNED";
                user.BanInfo = info;
                return user;
            });

        var request = new BanUserRequest
        {
            Reason = "Vi phạm nghiêm trọng TOS",
            Duration = "permanent",
            Note = "Khóa vĩnh viễn"
        };

        // Act
        var result = await _usersController.BanUser(userId, request);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<UserResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal("BANNED", response.Data!.Status);
        Assert.Null(response.Data.BanInfo!.BannedUntil);
        Assert.Equal("Vĩnh viễn", response.Data.BanInfo.DurationText);
    }

    [Fact]
    public async Task UnbanUser_ClearsBanInfoAndSetsActive()
    {
        // Arrange
        var userId = "user_to_unban";
        var user = new User
        {
            Id = userId,
            Username = "reformed_player",
            Status = "BANNED",
            BanInfo = new UserBanInfo { Reason = "Tạm khóa", Duration = "3d" }
        };

        _userRepoMock.Setup(r => r.GetByIdAsync(userId)).ReturnsAsync(user);
        _userRepoMock.Setup(r => r.UnbanUserAsync(userId))
            .ReturnsAsync(() =>
            {
                user.Status = "ACTIVE";
                user.BanInfo = null;
                return user;
            });

        // Act
        var result = await _usersController.UnbanUser(userId);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<UserResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal("ACTIVE", response.Data!.Status);
        Assert.Null(response.Data.BanInfo);
    }

    #endregion

    #region 3. Admin Store & Orders Tests

    [Fact]
    public async Task GetStoreStats_ReturnsCorrectStats()
    {
        // Arrange
        var payments = new List<Payment>
        {
            new() { Amount = 100000, Status = "success" },
            new() { Amount = 50000, Status = "success" },
            new() { Amount = 20000, Status = "cancel" }
        };

        var skins = new List<Skin>
        {
            new() { ItemKey = "SKIN_1", Status = "active" },
            new() { ItemKey = "SKIN_2", Status = "active" },
            new() { ItemKey = "SKIN_3", Status = "hidden" }
        };

        _paymentRepoMock.Setup(r => r.GetStoreStatsAsync()).ReturnsAsync(new PaymentAggregateStats
        {
            TotalRevenue = 150000,
            TotalOrders = 3,
            SuccessOrders = 2,
            CancelledOrders = 1
        });
        _skinRepoMock.Setup(r => r.GetSkinCountsAsync()).ReturnsAsync((2L, 3L));

        // Act
        var result = await _storeController.GetStoreStats();

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<AdminStoreStatsResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal(150000, response.Data!.TotalRevenue);
        Assert.Equal(3, response.Data.TotalOrders);
        Assert.Equal(2, response.Data.ActiveSkinsCount);
        Assert.Equal(3, response.Data.TotalSkinsCount);
    }

    [Fact]
    public async Task CancelOrder_WhenOrderExists_CancelsSuccessfully()
    {
        // Arrange
        var orderId = "order_123";
        _paymentRepoMock.Setup(r => r.CancelOrderAsync(orderId, It.IsAny<string>())).ReturnsAsync(true);

        // Act
        var result = await _storeController.CancelOrder(orderId, "Admin hủy đơn");

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<object>>(okResult.Value);
        Assert.True(response.Success);
        _paymentRepoMock.Verify(r => r.CancelOrderAsync(orderId, "Admin hủy đơn"), Times.Once);
    }

    [Fact]
    public async Task CreateSkin_WhenValid_CreatesSkinSuccessfully()
    {
        // Arrange
        var request = new CreateSkinRequest
        {
            ItemKey = "Soldier",
            Name = "Soldier",
            Category = "outfit",
            Price = 120000,
            Description = "Bộ giáp chiến thuật",
            ImageUrls = new List<string>
            {
                "/images/characters/multiplay-characters/soldier/img1.png",
                "/images/characters/multiplay-characters/soldier/img2.png"
            },
            Status = "active"
        };

        _skinRepoMock.Setup(r => r.GetByKeyAsync("soldier")).ReturnsAsync((Skin?)null);
        _skinRepoMock.Setup(r => r.CreateAsync(It.IsAny<Skin>())).ReturnsAsync((Skin s) =>
        {
            s.Id = "skin_soldier_id";
            return s;
        });

        // Act
        var result = await _storeController.CreateSkin(request);

        // Assert
        var createdResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status201Created, createdResult.StatusCode);
        var response = Assert.IsType<ApiResponse<SkinResponse>>(createdResult.Value);
        Assert.True(response.Success);
        Assert.Equal("soldier", response.Data!.ItemKey);
        Assert.Equal("Soldier", response.Data.Name);
        Assert.Equal("/images/characters/multiplay-characters/soldier/img1.png", response.Data.ImageUrl);
        Assert.Equal(2, response.Data.ImageUrls.Count);
    }

    [Fact]
    public async Task CreateSkin_WhenImageCountIsInvalid_ReturnsBadRequest()
    {
        // Arrange: 0 images
        var emptyImagesRequest = new CreateSkinRequest
        {
            ItemKey = "vanguard",
            Name = "Vanguard",
            Price = 10000,
            Description = "Missing images"
        };

        // Arrange: 5 images (exceeds max 4)
        var tooManyImagesRequest = new CreateSkinRequest
        {
            ItemKey = "vanguard",
            Name = "Vanguard",
            Price = 10000,
            Description = "Too many images",
            ImageUrls = new List<string> { "/1.png", "/2.png", "/3.png", "/4.png", "/5.png" }
        };

        // Act
        var emptyResult = await _storeController.CreateSkin(emptyImagesRequest);
        var tooManyResult = await _storeController.CreateSkin(tooManyImagesRequest);

        // Assert
        var badEmpty = Assert.IsType<BadRequestObjectResult>(emptyResult);
        Assert.False(Assert.IsType<ApiResponse<object>>(badEmpty.Value).Success);

        var badTooMany = Assert.IsType<BadRequestObjectResult>(tooManyResult);
        Assert.False(Assert.IsType<ApiResponse<object>>(badTooMany.Value).Success);
    }

    [Fact]
    public async Task GetAdminSkins_ReturnsActiveAndHiddenSkins_AndSupportsStatusAndSearchFilters()
    {
        // Arrange
        var now = DateTime.UtcNow;
        var soldier = new Skin { Id = "s1", ItemKey = "soldier", Name = "Soldier", Description = "Tactical armor", Status = "active", SalesCount = 3, Revenue = 6000, CreatedAt = now.AddHours(-2), UpdatedAt = now.AddHours(-1) };
        var student = new Skin { Id = "s2", ItemKey = "student", Name = "College Student", Description = "Hidden campus suit", Status = "hidden", SalesCount = 0, Revenue = 0, CreatedAt = now.AddHours(-1), UpdatedAt = now };

        _skinRepoMock.Setup(r => r.GetPagedAsync("all", null, 1, 50)).ReturnsAsync((new List<Skin> { student, soldier }, 2L));
        _skinRepoMock.Setup(r => r.GetPagedAsync("hidden", null, 1, 50)).ReturnsAsync((new List<Skin> { student }, 1L));
        _skinRepoMock.Setup(r => r.GetPagedAsync("all", "TACTICAL", 1, 50)).ReturnsAsync((new List<Skin> { soldier }, 1L));

        // Act: default "all" returns both active & hidden, newest first
        var allResult = Assert.IsType<OkObjectResult>(await _storeController.GetSkins());
        var allResponse = Assert.IsType<ApiResponse<List<SkinResponse>>>(allResult.Value);
        Assert.True(allResponse.Success);
        Assert.Equal(2, allResponse.Data!.Count);
        Assert.Equal("student", allResponse.Data[0].ItemKey);
        Assert.Equal("hidden", allResponse.Data[0].Status);
        Assert.Equal("soldier", allResponse.Data[1].ItemKey);
        Assert.Equal(3, allResponse.Data[1].SalesCount);
        Assert.Equal(6000, allResponse.Data[1].Revenue);

        // Act: filter status=hidden
        var hiddenResult = Assert.IsType<OkObjectResult>(await _storeController.GetSkins(status: "hidden"));
        var hiddenResponse = Assert.IsType<ApiResponse<List<SkinResponse>>>(hiddenResult.Value);
        var hiddenItem = Assert.Single(hiddenResponse.Data!);
        Assert.Equal("student", hiddenItem.ItemKey);
        Assert.Equal("hidden", hiddenItem.Status);

        // Act: filter search (case-insensitive against Name/ItemKey/Description)
        var searchResult = Assert.IsType<OkObjectResult>(await _storeController.GetSkins(search: "TACTICAL"));
        var searchResponse = Assert.IsType<ApiResponse<List<SkinResponse>>>(searchResult.Value);
        var searchItem = Assert.Single(searchResponse.Data!);
        Assert.Equal("soldier", searchItem.ItemKey);
    }

    [Fact]
    public async Task ToggleSkinStatus_TogglesActiveAndHidden()
    {
        // Arrange
        var skinId = "skin_123";
        var existing = new Skin { Id = skinId, Status = "active" };

        _skinRepoMock.Setup(r => r.GetByIdAsync(skinId)).ReturnsAsync(existing);
        _skinRepoMock.Setup(r => r.UpdateStatusAsync(skinId, "hidden", It.IsAny<DateTime>())).ReturnsAsync(true);

        // Act
        var result = await _storeController.ToggleSkinStatus(skinId, null);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<SkinResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal("hidden", response.Data!.Status);
    }

    #endregion

    #region 4. Media Upload Tests

    [Fact]
    public async Task UploadImage_WhenValid_ReturnsFileUrl()
    {
        // Arrange
        var fileMock = new Mock<IFormFile>();
        fileMock.Setup(f => f.Length).Returns(1024);
        fileMock.Setup(f => f.FileName).Returns("banner.png");

        _fileStorageMock.Setup(s => s.SaveImageAsync(fileMock.Object))
            .ReturnsAsync("/uploads/banner_uuid.png");

        // Act
        var result = await _uploadController.UploadImage(fileMock.Object);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<ImageUploadResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal("/uploads/banner_uuid.png", response.Data!.Url);
    }

    [Fact]
    public async Task UploadImage_WhenFileIsNull_ReturnsBadRequest()
    {
        // Act
        var result = await _uploadController.UploadImage(null!);

        // Assert
        var badRequestResult = Assert.IsType<BadRequestObjectResult>(result);
        var response = Assert.IsType<ApiResponse<object>>(badRequestResult.Value);
        Assert.False(response.Success);
    }

    #endregion
}

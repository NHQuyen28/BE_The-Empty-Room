using System.Security.Claims;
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

public class NewsTests
{
    private readonly Mock<INewsRepository> _newsRepoMock;
    private readonly NewsController _newsController;
    private readonly AdminNewsController _adminNewsController;

    public NewsTests()
    {
        _newsRepoMock = new Mock<INewsRepository>();
        _newsController = new NewsController(_newsRepoMock.Object);
        _adminNewsController = new AdminNewsController(_newsRepoMock.Object);

        // Setup Admin User Claims for AdminNewsController
        var adminClaims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "6a85ed0bfe74d50891c427be"),
            new(ClaimTypes.Name, "Root_Admin"),
            new(ClaimTypes.Role, "admin")
        };
        var identity = new ClaimsIdentity(adminClaims, "TestAuth");
        var claimsPrincipal = new ClaimsPrincipal(identity);

        _adminNewsController.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = claimsPrincipal }
        };
    }

    [Fact]
    public async Task GetPublishedNews_ReturnsPublishedListSuccessfully()
    {
        // Arrange
        var mockPosts = new List<NewsPost>
        {
            new()
            {
                Id = "60c72b2f9b1d8b2bad8e9991",
                Title = "Bản tin Anomaly Level 0",
                Category = "patch",
                Status = "published",
                Pinned = true,
                ViewsCount = 10,
                CreatedAt = DateTime.UtcNow
            },
            new()
            {
                Id = "60c72b2f9b1d8b2bad8e9992",
                Title = "Nhật ký khám phá Backrooms",
                Category = "devlog",
                Status = "published",
                Pinned = false,
                ViewsCount = 5,
                CreatedAt = DateTime.UtcNow.AddMinutes(-30)
            }
        };

        _newsRepoMock.Setup(r => r.GetPublishedAsync(It.IsAny<string?>()))
            .ReturnsAsync(mockPosts);

        // Act
        var result = await _newsController.GetPublishedNews(null);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<List<NewsPostResponse>>>(okResult.Value);
        Assert.True(response.Success);
        Assert.NotNull(response.Data);
        Assert.Equal(2, response.Data.Count);
        Assert.Equal("Bản tin Anomaly Level 0", response.Data[0].Title);
        Assert.True(response.Data[0].Pinned);
    }

    [Fact]
    public async Task GetNewsById_WhenPublishedExists_IncrementsViewsAndReturnsDetail()
    {
        // Arrange
        var testId = "60c72b2f9b1d8b2bad8e9991";
        var mockPost = new NewsPost
        {
            Id = testId,
            Title = "Chi tiết sự cố Thực tại",
            BodyText = "## CẢNH BÁO: KHÔNG DI CHUYỂN MỘT MÌNH\n![Minh họa](/img.png)",
            Category = "incident",
            Status = "published",
            ViewsCount = 101
        };

        _newsRepoMock.Setup(r => r.GetPublishedByIdAndIncrementViewsAsync(testId))
            .ReturnsAsync(mockPost);

        // Act
        var result = await _newsController.GetNewsDetail(testId);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<NewsPostResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.NotNull(response.Data);
        Assert.Equal(101, response.Data.ViewsCount);
        Assert.Contains("## CẢNH BÁO", response.Data.BodyText);
        Assert.Contains("![Minh họa](/img.png)", response.Data.BodyText);
    }

    [Fact]
    public async Task GetNewsById_WhenNotFoundOrDraft_ReturnsNotFound()
    {
        // Arrange
        var testId = "60c72b2f9b1d8b2bad8e9999";
        _newsRepoMock.Setup(r => r.GetPublishedByIdAndIncrementViewsAsync(testId))
            .ReturnsAsync((NewsPost?)null);

        // Act
        var result = await _newsController.GetNewsDetail(testId);

        // Assert
        var notFoundResult = Assert.IsType<NotFoundObjectResult>(result);
        var response = Assert.IsType<ApiResponse<object>>(notFoundResult.Value);
        Assert.False(response.Success);
    }

    [Fact]
    public async Task AdminNews_CreateNews_PreservesMarkdownBodyAndSetsAdminAuthor()
    {
        // Arrange
        var request = new CreateNewsPostRequest
        {
            Title = "Bản vá giao thức v1.3",
            Category = "patch",
            Summary = "Bản tóm tắt cập nhật",
            BodyText = "### Mục 1: Cố định vết nứt\n\n- Thay đổi tọa độ\n- Ghim đối tượng",
            Author = "Admin Test",
            AuthorRole = "Lead Dev",
            Pinned = true,
            Status = "published"
        };

        _newsRepoMock.Setup(r => r.CreateAsync(It.IsAny<NewsPost>()))
            .ReturnsAsync((NewsPost p) =>
            {
                p.Id = "60c72b2f9b1d8b2bad8e9995";
                return p;
            });

        // Act
        var result = await _adminNewsController.CreateNews(request);

        // Assert
        var createdResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status201Created, createdResult.StatusCode);
        var response = Assert.IsType<ApiResponse<NewsPostResponse>>(createdResult.Value);
        Assert.True(response.Success);
        Assert.NotNull(response.Data);
        Assert.Equal("Bản vá giao thức v1.3", response.Data.Title);
        Assert.Equal("### Mục 1: Cố định vết nứt\n\n- Thay đổi tọa độ\n- Ghim đối tượng", response.Data.BodyText);
        Assert.True(response.Data.Pinned);
        Assert.Equal("Root_Admin", response.Data.LastEditedBy);
    }

    [Fact]
    public async Task AdminNews_UpdatePinStatus_TogglesOrSetsPinCorrectly()
    {
        // Arrange
        var testId = "60c72b2f9b1d8b2bad8e9991";
        var existing = new NewsPost { Id = testId, Pinned = false };

        _newsRepoMock.Setup(r => r.GetByIdAsync(testId)).ReturnsAsync(existing);
        _newsRepoMock.Setup(r => r.UpdatePinStatusAsync(testId, true)).ReturnsAsync(true);

        // Act - Toggle without body
        var result = await _adminNewsController.TogglePin(testId, null);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<NewsPostResponse>>(okResult.Value);
        Assert.True(response.Success);
        _newsRepoMock.Verify(r => r.UpdatePinStatusAsync(testId, true), Times.Once);
    }

    [Fact]
    public async Task AdminNews_ToggleStatus_UpdatesStatusSuccessfully()
    {
        // Arrange
        var testId = "60c72b2f9b1d8b2bad8e9991";
        var existing = new NewsPost { Id = testId, Status = "draft" };
        _newsRepoMock.Setup(r => r.GetByIdAsync(testId)).ReturnsAsync(existing);
        _newsRepoMock.Setup(r => r.UpdateStatusAsync(testId, "published")).ReturnsAsync(true);

        // Act
        var result = await _adminNewsController.ToggleStatus(testId, new NewsStatusRequest { Status = "published" });

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<NewsPostResponse>>(okResult.Value);
        Assert.True(response.Success);
        _newsRepoMock.Verify(r => r.UpdateStatusAsync(testId, "published"), Times.Once);
    }

    [Fact]
    public async Task AdminNews_DeleteNews_WhenPostExists_ReturnsOk()
    {
        // Arrange
        var testId = "60c72b2f9b1d8b2bad8e9991";
        var existing = new NewsPost { Id = testId };
        _newsRepoMock.Setup(r => r.GetByIdAsync(testId)).ReturnsAsync(existing);
        _newsRepoMock.Setup(r => r.DeleteAsync(testId)).ReturnsAsync(true);

        // Act
        var result = await _adminNewsController.DeleteNews(testId);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<object>>(okResult.Value);
        Assert.True(response.Success);
        _newsRepoMock.Verify(r => r.DeleteAsync(testId), Times.Once);
    }

    [Fact]
    public async Task AdminNews_GetAllNews_ReturnsAllPostsWithFilter()
    {
        // Arrange
        var mockPosts = new List<NewsPost>
        {
            new() { Id = "60c72b2f9b1d8b2bad8e9991", Title = "Post 1", Status = "draft" },
            new() { Id = "60c72b2f9b1d8b2bad8e9992", Title = "Post 2", Status = "published" }
        };

        _newsRepoMock.Setup(r => r.GetAllAsync("patch", "all", "anomaly"))
            .ReturnsAsync(mockPosts);

        // Act
        var result = await _adminNewsController.GetAllNews("patch", "all", "anomaly");

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<List<NewsPostResponse>>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal(2, response.Data!.Count);
    }

    [Fact]
    public async Task AdminNews_GetNewsById_WhenPostExists_ReturnsOk()
    {
        // Arrange
        var testId = "60c72b2f9b1d8b2bad8e9991";
        var mockPost = new NewsPost { Id = testId, Title = "Admin Draft Detail", Status = "draft" };
        _newsRepoMock.Setup(r => r.GetByIdAsync(testId)).ReturnsAsync(mockPost);

        // Act
        var result = await _adminNewsController.GetNewsById(testId);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var response = Assert.IsType<ApiResponse<NewsPostResponse>>(okResult.Value);
        Assert.True(response.Success);
        Assert.Equal("Admin Draft Detail", response.Data!.Title);
    }
}

using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using TheEmptyRoom.Infrastructure.Data;
using TheEmptyRoom.Infrastructure.Interfaces;
using TheEmptyRoom.Infrastructure.Models;

namespace TheEmptyRoom.Infrastructure.Repositories;

public class UserRepository : IUserRepository
{
    private readonly MongoDbContext _context;

    public UserRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<List<User>> GetAllAsync()
    {
        return await _context.Users.Find(_ => true).ToListAsync();
    }

    public async Task<List<User>> GetAllAsync(int page, int pageSize)
    {
        return await _context.Users
            .Find(_ => true)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync();
    }

    public async Task<User?> GetByIdAsync(string id)
    {
        return await _context.Users.Find(u => u.Id == id).FirstOrDefaultAsync();
    }

    public async Task<User?> GetByUsernameAsync(string username)
    {
        var pattern = $"^{Regex.Escape(username.Trim())}$";
        var filter = Builders<User>.Filter.Regex(u => u.Username, new BsonRegularExpression(pattern, "i"));
        return await _context.Users.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<User?> GetByEmailAsync(string email)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        return await _context.Users
            .Find(u => u.Email == trimmedEmail)
            .FirstOrDefaultAsync();
    }

    public async Task<User?> GetByUsernameOrEmailAsync(string identifier)
    {
        var trimmed = identifier.Trim();
        var lower = trimmed.ToLowerInvariant();
        var pattern = $"^{Regex.Escape(trimmed)}$";
        var filter = Builders<User>.Filter.Or(
            Builders<User>.Filter.Regex(u => u.Username, new BsonRegularExpression(pattern, "i")),
            Builders<User>.Filter.Eq(u => u.Email, lower));
        return await _context.Users.Find(filter).FirstOrDefaultAsync();
    }

    public async Task<bool> ExistsByUsernameAsync(string username)
    {
        var pattern = $"^{Regex.Escape(username.Trim())}$";
        var filter = Builders<User>.Filter.Regex(u => u.Username, new BsonRegularExpression(pattern, "i"));
        return await _context.Users.Find(filter).AnyAsync();
    }

    public async Task<bool> ExistsByEmailAsync(string email)
    {
        var trimmedEmail = email.Trim().ToLowerInvariant();
        return await _context.Users
            .Find(u => u.Email == trimmedEmail)
            .AnyAsync();
    }

    public async Task<User> CreateAsync(User user)
    {
        await _context.Users.InsertOneAsync(user);
        return user;
    }

    public async Task UpdateAsync(User user)
    {
        await _context.Users.ReplaceOneAsync(u => u.Id == user.Id, user);
    }

    public async Task DeleteAsync(string id)
    {
        await _context.Users.DeleteOneAsync(u => u.Id == id);
    }
}

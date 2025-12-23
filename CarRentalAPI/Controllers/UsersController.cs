using CarRentalAPI.Data;
using CarRentalAPI.DTOs;
using CarRentalAPI.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace CarRentalAPI.Controllers
{
    /// <summary>
    /// Controller quản lý người dùng - Chỉ Admin mới có quyền truy cập
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "Admin")] // Chỉ Admin mới có quyền truy cập
    public class UsersController : ControllerBase
    {
        private readonly AppDbContext _context;

        /// <summary>
        /// Constructor - Inject AppDbContext
        /// </summary>
        public UsersController(AppDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// Lấy danh sách tất cả người dùng (Admin only)
        /// GET: api/Users
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetAllUsers()
        {
            try
            {
                // Lấy danh sách tất cả người dùng
                var users = await _context.Users
                    .OrderByDescending(u => u.CreatedAt)
                    .Select(u => new UserManagementDTO.UserListDTO
                    {
                        UserID = u.UserID,
                        FullName = u.FullName,
                        Email = u.Email,
                        Phone = u.Phone,
                        Address = u.Address,
                        Role = u.Role,
                        IsActive = u.IsActive,
                        IsLocked = u.IsLocked,
                        CreatedAt = u.CreatedAt,
                        UpdatedAt = u.UpdatedAt
                    })
                    .ToListAsync();

                return Ok(users);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = $"Lỗi khi lấy danh sách người dùng: {ex.Message}" });
            }
        }

        /// <summary>
        /// Lấy thông tin chi tiết một người dùng theo ID (Admin only)
        /// GET: api/Users/{id}
        /// </summary>
        [HttpGet("{id}")]
        public async Task<IActionResult> GetUserById(int id)
        {
            try
            {
                var user = await _context.Users
                    .Where(u => u.UserID == id)
                    .Select(u => new UserManagementDTO.UserListDTO
                    {
                        UserID = u.UserID,
                        FullName = u.FullName,
                        Email = u.Email,
                        Phone = u.Phone,
                        Address = u.Address,
                        Role = u.Role,
                        IsActive = u.IsActive,
                        IsLocked = u.IsLocked,
                        CreatedAt = u.CreatedAt,
                        UpdatedAt = u.UpdatedAt
                    })
                    .FirstOrDefaultAsync();

                if (user == null)
                    return NotFound(new { error = "Không tìm thấy người dùng" });

                return Ok(user);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = $"Lỗi khi lấy thông tin người dùng: {ex.Message}" });
            }
        }

        /// <summary>
        /// Khóa tài khoản người dùng (Admin only)
        /// PUT: api/Users/{id}/lock
        /// </summary>
        [HttpPut("{id}/lock")]
        public async Task<IActionResult> LockUser(int id)
        {
            try
            {
                var user = await _context.Users.FindAsync(id);
                if (user == null)
                    return NotFound(new { error = "Không tìm thấy người dùng" });

                // Không cho phép khóa chính mình
                var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");
                if (user.UserID == currentUserId)
                    return BadRequest(new { error = "Bạn không thể khóa chính tài khoản của mình" });

                // Không cho phép khóa Admin khác
                if (user.Role == "Admin")
                    return BadRequest(new { error = "Không thể khóa tài khoản Admin" });

                // Cập nhật trạng thái khóa
                user.IsLocked = true;
                user.UpdatedAt = DateTime.Now;
                _context.Users.Update(user);
                await _context.SaveChangesAsync();

                return Ok(new { message = $"Đã khóa tài khoản của người dùng: {user.FullName}" });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = $"Lỗi khi khóa tài khoản: {ex.Message}" });
            }
        }

        /// <summary>
        /// Mở khóa tài khoản người dùng (Admin only)
        /// PUT: api/Users/{id}/unlock
        /// </summary>
        [HttpPut("{id}/unlock")]
        public async Task<IActionResult> UnlockUser(int id)
        {
            try
            {
                var user = await _context.Users.FindAsync(id);
                if (user == null)
                    return NotFound(new { error = "Không tìm thấy người dùng" });

                // Cập nhật trạng thái mở khóa
                user.IsLocked = false;
                user.UpdatedAt = DateTime.Now;
                _context.Users.Update(user);
                await _context.SaveChangesAsync();

                return Ok(new { message = $"Đã mở khóa tài khoản của người dùng: {user.FullName}" });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = $"Lỗi khi mở khóa tài khoản: {ex.Message}" });
            }
        }

        /// <summary>
        /// Toggle trạng thái khóa/mở tài khoản (Admin only)
        /// PUT: api/Users/{id}/toggle-lock
        /// </summary>
        [HttpPut("{id}/toggle-lock")]
        public async Task<IActionResult> ToggleLockUser(int id, [FromBody] UserManagementDTO.LockUnlockUserDTO dto)
        {
            try
            {
                var user = await _context.Users.FindAsync(id);
                if (user == null)
                    return NotFound(new { error = "Không tìm thấy người dùng" });

                // Không cho phép khóa chính mình
                var currentUserId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");
                if (user.UserID == currentUserId && dto.IsLocked)
                    return BadRequest(new { error = "Bạn không thể khóa chính tài khoản của mình" });

                // Không cho phép khóa Admin khác
                if (user.Role == "Admin" && dto.IsLocked)
                    return BadRequest(new { error = "Không thể khóa tài khoản Admin" });

                // Cập nhật trạng thái
                user.IsLocked = dto.IsLocked;
                user.UpdatedAt = DateTime.Now;
                _context.Users.Update(user);
                await _context.SaveChangesAsync();

                var action = dto.IsLocked ? "khóa" : "mở khóa";
                return Ok(new { message = $"Đã {action} tài khoản của người dùng: {user.FullName}" });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { error = $"Lỗi khi cập nhật trạng thái tài khoản: {ex.Message}" });
            }
        }
    }
}


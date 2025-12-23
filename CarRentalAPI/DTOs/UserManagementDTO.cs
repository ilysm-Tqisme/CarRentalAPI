namespace CarRentalAPI.DTOs
{
    /// <summary>
    /// DTO cho quản lý người dùng - Admin
    /// </summary>
    public class UserManagementDTO
    {
        /// <summary>
        /// DTO hiển thị danh sách người dùng
        /// </summary>
        public class UserListDTO
        {
            public int UserID { get; set; }
            public string FullName { get; set; } = string.Empty;
            public string Email { get; set; } = string.Empty;
            public string? Phone { get; set; }
            public string? Address { get; set; }
            public string Role { get; set; } = "User";
            public bool IsActive { get; set; } = true;
            public bool IsLocked { get; set; } = false;
            public DateTime CreatedAt { get; set; }
            public DateTime UpdatedAt { get; set; }
        }

        /// <summary>
        /// DTO cập nhật trạng thái khóa/mở tài khoản
        /// </summary>
        public class LockUnlockUserDTO
        {
            public bool IsLocked { get; set; }
        }
    }
}


using CarRentalAPI.Data;
using CarRentalAPI.DTOs;
using CarRentalAPI.Models;
using Microsoft.EntityFrameworkCore;

namespace CarRentalAPI.Services
{
    public class RentalService : IRentalService
    {
        private readonly AppDbContext _context;

        public RentalService(AppDbContext context)
        {
            _context = context;
        }

        // ===== USER: Tạo đơn thuê =====
        /// <summary>
        /// Tạo đơn thuê xe mới
        /// Kiểm tra xe có sẵn sàng (Status = "Available") và không bị đặt trong khoảng thời gian này
        /// </summary>
        public async Task<RentalResponse?> CreateRentalAsync(int userId, CreateRentalRequest req)
        {
            try
            {
                // Kiểm tra người dùng tồn tại
                var user = await _context.Users.FindAsync(userId);
                if (user == null) 
                    throw new Exception("Người dùng không tồn tại");

                // Kiểm tra người dùng có bị khóa không
                if (user.IsLocked)
                    throw new Exception("Tài khoản của bạn đã bị khóa. Vui lòng liên hệ Admin.");

                // Kiểm tra xe tồn tại - Sử dụng FindAsync để lấy entity được track
                var vehicle = await _context.Vehicles.FindAsync(req.VehicleId);
                if (vehicle == null) 
                    throw new Exception("Xe không tồn tại");

                // Kiểm tra xe có đang hoạt động không
                if (!vehicle.IsActive)
                    throw new Exception("Xe này hiện không khả dụng");

                // Kiểm tra trạng thái xe - Nếu xe đã được đặt (Status != "Available") thì không cho phép đặt
                if (vehicle.Status != "Available")
                    throw new Exception($"Xe này đã được đặt. Trạng thái hiện tại: {vehicle.Status}");

                // Kiểm tra ngày hợp lệ
                if (req.RentalDate >= req.ReturnDate)
                    throw new Exception("Ngày trả phải sau ngày mượn");

                if (req.RentalDate < DateTime.Now.Date)
                    throw new Exception("Ngày mượn không thể trong quá khứ");

                // Kiểm tra xe có bị đặt trong khoảng thời gian này không
                var conflicting = await _context.Rentals
                    .Where(r => r.VehicleId == req.VehicleId &&
                                r.Status != "Rejected" && 
                                r.Status != "Cancelled" &&
                                r.Status != "Completed" && // Đơn đã hoàn thành không còn conflict
                                r.RentalDate < req.ReturnDate &&
                                r.ReturnDate > req.RentalDate)
                    .FirstOrDefaultAsync();

                if (conflicting != null)
                    throw new Exception("Xe không có sẵn trong khoảng thời gian này. Xe đã được đặt từ trước.");

                // Tính toán giá
                var rentalDays = (req.ReturnDate.Date - req.RentalDate.Date).Days;
                var totalPrice = rentalDays * vehicle.PricePerDay;

                // Tạo đơn thuê mới
                var rental = new Rental
                {
                    UserId = userId,
                    VehicleId = req.VehicleId,
                    RentalDate = req.RentalDate.Date,
                    ReturnDate = req.ReturnDate.Date,
                    DailyRate = vehicle.PricePerDay,
                    TotalPrice = totalPrice,
                    RemainingAmount = totalPrice,
                    Status = "Pending", // Trạng thái chờ duyệt
                    CreatedDate = DateTime.Now
                };

                // Lưu đơn thuê
                _context.Rentals.Add(rental);
                
                // Cập nhật trạng thái xe thành "Reserved" (Đã được đặt, chờ duyệt)
                // Entity đã được track từ FindAsync, chỉ cần cập nhật thuộc tính
                vehicle.Status = "Reserved";
                vehicle.UpdatedAt = DateTime.Now;
                
                // Lưu thay đổi vào database - Cả Rental và Vehicle đều được cập nhật
                await _context.SaveChangesAsync();

                // Reload vehicle từ database để đảm bảo trạng thái đã được cập nhật
                // và trả về dữ liệu mới nhất
                await _context.Entry(vehicle).ReloadAsync();

                return MapToResponse(rental, vehicle, user);
            }
            catch (Exception ex)
            {
                throw new Exception($"Lỗi tạo đơn thuê: {ex.Message}");
            }
        }

        // ===== USER: Xem đơn thuê của tôi =====
        public async Task<List<RentalResponse>> GetUserRentalsAsync(int userId)
        {
            var rentals = await _context.Rentals
                .Where(r => r.UserId == userId)
                .Include(r => r.Vehicle)
                .Include(r => r.User)
                .OrderByDescending(r => r.CreatedDate)
                .ToListAsync();

            return rentals.Select(r => MapToResponse(r, r.Vehicle, r.User)).ToList();
        }

        // ===== USER: Chi tiết đơn thuê =====
        public async Task<RentalResponse?> GetRentalByIdAsync(int rentalId, int userId)
        {
            var rental = await _context.Rentals
                .Where(r => r.Id == rentalId && r.UserId == userId)
                .Include(r => r.Vehicle)
                .Include(r => r.User)
                .FirstOrDefaultAsync();

            if (rental == null) return null;
            return MapToResponse(rental, rental.Vehicle, rental.User);
        }

        // ===== USER: Hủy đơn thuê (chỉ Pending) =====
        /// <summary>
        /// Hủy đơn thuê - Chỉ có thể hủy khi đơn ở trạng thái Pending
        /// Khi hủy, cập nhật trạng thái xe về "Available" nếu không còn đơn nào khác đang active
        /// </summary>
        public async Task<bool> CancelRentalAsync(int rentalId, int userId)
        {
            var rental = await _context.Rentals
                .Include(r => r.Vehicle)
                .FirstOrDefaultAsync(r => r.Id == rentalId);

            if (rental == null || rental.UserId != userId)
                return false;

            if (rental.Status != "Pending")
                throw new Exception("Chỉ có thể hủy đơn ở trạng thái chờ duyệt");

            // Cập nhật trạng thái đơn thành Cancelled
            rental.Status = "Cancelled";
            rental.UpdatedDate = DateTime.Now;
            _context.Rentals.Update(rental);

            // Kiểm tra xem có đơn thuê nào khác đang active cho xe này không
            var hasActiveRental = await _context.Rentals
                .AnyAsync(r => r.VehicleId == rental.VehicleId &&
                              r.Id != rentalId &&
                              r.Status != "Rejected" &&
                              r.Status != "Cancelled" &&
                              r.Status != "Completed");

            // Nếu không còn đơn nào active, cập nhật trạng thái xe về Available
            if (!hasActiveRental && rental.Vehicle != null)
            {
                rental.Vehicle.Status = "Available";
                rental.Vehicle.UpdatedAt = DateTime.Now;
                _context.Vehicles.Update(rental.Vehicle);
            }

            await _context.SaveChangesAsync();
            return true;
        }

        // ===== REALTIME: Tính giá theo ngày =====
        public async Task<CalculatePriceResponse> CalculatePriceAsync(CalculatePriceRequest req)
        {
            var vehicle = await _context.Vehicles.FindAsync(req.VehicleId);
            if (vehicle == null)
                throw new Exception("Xe không tồn tại");

            if (req.RentalDate >= req.ReturnDate)
                throw new Exception("Ngày trả phải sau ngày mượn");

            var rentalDays = (req.ReturnDate.Date - req.RentalDate.Date).Days;
            var totalPrice = rentalDays * vehicle.PricePerDay;

            return new CalculatePriceResponse
            {
                RentalDays = rentalDays,
                DailyRate = vehicle.PricePerDay,
                TotalPrice = totalPrice
            };
        }

        // ===== USER: Đánh giá xe =====
        public async Task<bool> RateRentalAsync(int rentalId, int userId, RatingRequest req)
        {
            var rental = await _context.Rentals.FindAsync(rentalId);
            if (rental == null || rental.UserId != userId)
                return false;

            if (rental.Status != "Completed")
                throw new Exception("Chỉ có thể đánh giá đơn thuê hoàn thành");

            if (req.Rating < 1 || req.Rating > 5)
                throw new Exception("Đánh giá phải từ 1-5 sao");

            rental.Rating = req.Rating;
            rental.Review = req.Review;
            rental.UpdatedDate = DateTime.Now;
            _context.Rentals.Update(rental);
            await _context.SaveChangesAsync();
            return true;
        }

        // ===== ADMIN: Xem tất cả đơn thuê =====
        public async Task<List<RentalResponse>> GetAllRentalsAsync(string? status = null)
        {
            var query = _context.Rentals
                .Include(r => r.Vehicle)
                .Include(r => r.User)
                .AsQueryable();

            if (!string.IsNullOrEmpty(status))
                query = query.Where(r => r.Status == status);

            var rentals = await query.OrderByDescending(r => r.CreatedDate).ToListAsync();
            return rentals.Select(r => MapToResponse(r, r.Vehicle, r.User)).ToList();
        }

        // ===== ADMIN: Duyệt đơn thuê =====
        /// <summary>
        /// Admin duyệt đơn thuê
        /// Khi duyệt, cập nhật trạng thái xe thành "Rented" (Đang được thuê)
        /// </summary>
        public async Task<RentalResponse?> ApproveRentalAsync(int rentalId, int adminId)
        {
            var rental = await _context.Rentals
                .Include(r => r.Vehicle)
                .Include(r => r.User)
                .FirstOrDefaultAsync(r => r.Id == rentalId);

            if (rental == null)
                return null;

            if (rental.Status != "Pending")
                throw new Exception("Chỉ có thể duyệt đơn ở trạng thái chờ duyệt");

            // Cập nhật trạng thái đơn thành Approved
            rental.Status = "Approved";
            rental.ApprovedById = adminId;
            rental.ApprovedDate = DateTime.Now;
            rental.UpdatedDate = DateTime.Now;
            _context.Rentals.Update(rental);

            // Cập nhật trạng thái xe thành "Rented" (Đang được thuê)
            if (rental.Vehicle != null)
            {
                rental.Vehicle.Status = "Rented";
                rental.Vehicle.UpdatedAt = DateTime.Now;
                _context.Vehicles.Update(rental.Vehicle);
            }

            await _context.SaveChangesAsync();

            return MapToResponse(rental, rental.Vehicle, rental.User);
        }

        // ===== ADMIN: Từ chối đơn thuê =====
        /// <summary>
        /// Admin từ chối đơn thuê
        /// Khi từ chối, cập nhật trạng thái xe về "Available" nếu không còn đơn nào khác đang active
        /// </summary>
        public async Task<RentalResponse?> RejectRentalAsync(int rentalId, int adminId, string? reason)
        {
            var rental = await _context.Rentals
                .Include(r => r.Vehicle)
                .Include(r => r.User)
                .FirstOrDefaultAsync(r => r.Id == rentalId);

            if (rental == null)
                return null;

            if (rental.Status != "Pending")
                throw new Exception("Chỉ có thể từ chối đơn ở trạng thái chờ duyệt");

            // Cập nhật trạng thái đơn thành Rejected
            rental.Status = "Rejected";
            rental.RejectionReason = reason;
            rental.ApprovedById = adminId;
            rental.ApprovedDate = DateTime.Now;
            rental.UpdatedDate = DateTime.Now;
            _context.Rentals.Update(rental);

            // Kiểm tra xem có đơn thuê nào khác đang active cho xe này không
            var hasActiveRental = await _context.Rentals
                .AnyAsync(r => r.VehicleId == rental.VehicleId &&
                              r.Id != rentalId &&
                              r.Status != "Rejected" &&
                              r.Status != "Cancelled" &&
                              r.Status != "Completed");

            // Nếu không còn đơn nào active, cập nhật trạng thái xe về Available
            if (!hasActiveRental && rental.Vehicle != null)
            {
                rental.Vehicle.Status = "Available";
                rental.Vehicle.UpdatedAt = DateTime.Now;
                _context.Vehicles.Update(rental.Vehicle);
            }

            await _context.SaveChangesAsync();

            return MapToResponse(rental, rental.Vehicle, rental.User);
        }

        // ===== ADMIN: Hủy đơn (Admin) =====
        /// <summary>
        /// Admin hủy đơn thuê
        /// Khi hủy, cập nhật trạng thái xe về "Available" nếu không còn đơn nào khác đang active
        /// </summary>
        public async Task<RentalResponse?> CancelRentalAdminAsync(int rentalId, int adminId, string? reason)
        {
            var rental = await _context.Rentals
                .Include(r => r.Vehicle)
                .Include(r => r.User)
                .FirstOrDefaultAsync(r => r.Id == rentalId);

            if (rental == null)
                return null;

            if (rental.Status == "Completed" || rental.Status == "Cancelled" || rental.Status == "Rejected")
                throw new Exception("Không thể hủy đơn ở trạng thái này");

            // Cập nhật trạng thái đơn thành Cancelled
            rental.Status = "Cancelled";
            rental.Notes = reason ?? "Admin hủy";
            rental.UpdatedDate = DateTime.Now;
            _context.Rentals.Update(rental);

            // Kiểm tra xem có đơn thuê nào khác đang active cho xe này không
            var hasActiveRental = await _context.Rentals
                .AnyAsync(r => r.VehicleId == rental.VehicleId &&
                              r.Id != rentalId &&
                              r.Status != "Rejected" &&
                              r.Status != "Cancelled" &&
                              r.Status != "Completed");

            // Nếu không còn đơn nào active, cập nhật trạng thái xe về Available
            if (!hasActiveRental && rental.Vehicle != null)
            {
                rental.Vehicle.Status = "Available";
                rental.Vehicle.UpdatedAt = DateTime.Now;
                _context.Vehicles.Update(rental.Vehicle);
            }

            await _context.SaveChangesAsync();

            return MapToResponse(rental, rental.Vehicle, rental.User);
        }

        // ===== ADMIN: Xác nhận trả xe =====
        /// <summary>
        /// Admin xác nhận đã trả xe
        /// Cập nhật trạng thái đơn thành "Completed" và trạng thái xe về "Available"
        /// </summary>
        public async Task<RentalResponse?> ConfirmReturnVehicleAsync(int rentalId, int adminId)
        {
            var rental = await _context.Rentals
                .Include(r => r.Vehicle)
                .Include(r => r.User)
                .FirstOrDefaultAsync(r => r.Id == rentalId);

            if (rental == null)
                return null;

            // Chỉ có thể xác nhận trả xe khi đơn ở trạng thái Approved hoặc Renting
            if (rental.Status != "Approved" && rental.Status != "Renting")
                throw new Exception("Chỉ có thể xác nhận trả xe khi đơn ở trạng thái Approved hoặc Renting");

            // Cập nhật trạng thái đơn thành Completed
            rental.Status = "Completed";
            rental.UpdatedDate = DateTime.Now;
            rental.Notes = $"Đã xác nhận trả xe bởi Admin (ID: {adminId}) vào {DateTime.Now}";
            _context.Rentals.Update(rental);

            // Cập nhật trạng thái xe về Available (Sẵn sàng)
            if (rental.Vehicle != null)
            {
                rental.Vehicle.Status = "Available";
                rental.Vehicle.UpdatedAt = DateTime.Now;
                _context.Vehicles.Update(rental.Vehicle);
            }

            await _context.SaveChangesAsync();

            return MapToResponse(rental, rental.Vehicle, rental.User);
        }

        // ===== ADMIN: Thống kê =====
        public async Task<RentalStatistics> GetStatisticsAsync(DateTime? fromDate, DateTime? toDate)
        {
            var query = _context.Rentals.AsQueryable();

            if (fromDate.HasValue)
                query = query.Where(r => r.CreatedDate >= fromDate.Value);

            if (toDate.HasValue)
                query = query.Where(r => r.CreatedDate <= toDate.Value);

            var totalRentals = await query.CountAsync();
            var approvedRentals = await query.Where(r => r.Status == "Approved" || r.Status == "Active" || r.Status == "Completed").CountAsync();
            var completedRentals = await query.Where(r => r.Status == "Completed").CountAsync();
            var totalRevenue = await query.Where(r => r.Status == "Completed").SumAsync(r => r.TotalPrice);
            var avgRating = await query.Where(r => r.Rating.HasValue).AverageAsync(r => (double?)r.Rating) ?? 0;

            return new RentalStatistics
            {
                TotalRentals = totalRentals,
                ApprovedRentals = approvedRentals,
                CompletedRentals = completedRentals,
                TotalRevenue = totalRevenue,
                AvgRating = (decimal)avgRating
            };
        }

        // ===== Helper: Map to Response =====
        private RentalResponse MapToResponse(Rental rental, Vehicle? vehicle, User? user)
        {
            var rentalDays = (rental.ReturnDate.Date - rental.RentalDate.Date).Days;
            return new RentalResponse
            {
                Id = rental.Id,
                VehicleId = rental.VehicleId,
                VehicleName = vehicle?.VehicleName,
                VehicleImage = vehicle?.VehicleImage,
                UserId = rental.UserId,
                UserName = user?.FullName,
                UserPhone = user?.Phone,
                RentalDate = rental.RentalDate,
                ReturnDate = rental.ReturnDate,
                RentalDays = rentalDays,
                DailyRate = rental.DailyRate,
                TotalPrice = rental.TotalPrice,
                PaidAmount = rental.PaidAmount,
                RemainingAmount = rental.RemainingAmount,
                Status = rental.Status,
                RejectionReason = rental.RejectionReason,
                CreatedDate = rental.CreatedDate,
                ApprovedDate = rental.ApprovedDate,
                Rating = rental.Rating,
                Review = rental.Review
            };
        }
    }
}

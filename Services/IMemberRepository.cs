using Ultimate_Fight_Club_X.Models;

namespace Ultimate_Fight_Club_X.Services;

public interface IMemberRepository
{
    // Members
    Task<List<Member>> GetMembersAsync();
    Task<Member?> GetMemberAsync(int id);
    Task<List<Member>> GetActiveMembersByGroupAsync(string group);
    Task<bool> OibExistsAsync(string oib, int? excludeId = null);
    Task AddMemberAsync(Member member);
    Task UpdateMemberAsync(Member member);
    Task DeleteMemberAsync(int memberId);

    // Attendance
    Task<HashSet<int>> GetPresentMemberIdsAsync(DateTime date);
    Task SetAttendanceAsync(int memberId, DateTime date, bool present);
    Task<List<DateTime>> GetAttendanceDatesAsync(int memberId);
    Task<List<Attendance>> GetAllAttendanceAsync();

    // Payments
    Task AddPaymentAsync(Payment payment);
    Task<List<Payment>> GetPaymentsAsync(int memberId);
    Task<List<Payment>> GetAllPaymentsAsync();
    Task<DateTime?> GetLatestValidUntilAsync(int memberId);
    Task<Dictionary<int, DateTime>> GetLatestValidUntilByMemberAsync();
}
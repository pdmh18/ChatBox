using System;
using System.Text.Json.Serialization;

namespace Application.Common.DTOs.Ai
{
    public class TaskRiskAiRequest
    {
        [JsonPropertyName("SoGioUocTinh")]
        public double SoGioUocTinh { get; set; }

        [JsonPropertyName("SoNamKinhNghiemNhanSu")]
        public double SoNamKinhNghiemNhanSu { get; set; }

        [JsonPropertyName("KhoiLuongHienTaiNhanSu")]
        public double KhoiLuongHienTaiNhanSu { get; set; }

        [JsonPropertyName("SoCongViecPhuThuocTruoc")]
        public int SoCongViecPhuThuocTruoc { get; set; }

        [JsonPropertyName("DoUuTien_Encoded")]
        public int DoUuTienEncoded { get; set; }
    }

    public class TaskRiskAiResponse
    {
        [JsonPropertyName("xac_suat_tre_han")]
        public double XacSuatTreHan { get; set; }

        [JsonPropertyName("du_bao_tre_han")]
        public bool DuBaoTreHan { get; set; }

        [JsonPropertyName("muc_do_rui_ro")]
        public string MucDoRuiRo { get; set; } = string.Empty;

        [JsonPropertyName("nguyen_nhan")]
        public string? NguyenNhan { get; set; }
    }

    public class StaffMatchAiRequest
    {
        [JsonPropertyName("SoGioUocTinh")]
        public double SoGioUocTinh { get; set; }

        [JsonPropertyName("PhanTramTaiNhanSu")]
        public double PhanTramTaiNhanSu { get; set; }

        [JsonPropertyName("DiemChatLuongTrungBinhLichSu")]
        public double DiemChatLuongTrungBinhLichSu { get; set; }
    }

    public class StaffMatchAiResponse
    {
        [JsonPropertyName("xac_suat_hieu_qua")]
        public double XacSuatHieuQua { get; set; }

        [JsonPropertyName("de_xuat_giao_viec")]
        public bool DeXuatGiaoViec { get; set; }

        [JsonPropertyName("muc_do_phu_hop")]
        public string MucDoPhuHop { get; set; } = string.Empty;

        [JsonPropertyName("nguyen_nhan")]
        public string? NguyenNhan { get; set; }
    }

    public class BottleneckAiResponse
    {
        [JsonPropertyName("MaCongViec")]
        public int MaCongViec { get; set; }

        [JsonPropertyName("SoTaskBiAnhHuongPhiaSau")]
        public int SoTaskBiAnhHuongPhiaSau { get; set; }

        [JsonPropertyName("bottleneck_score")]
        public double BottleneckScore { get; set; }
    }

    public class AiTaskDataDto
    {
        public int MaCongViec { get; set; }
        public int MaDuAn { get; set; }
        public int? MaSprint { get; set; }
        public string TenCongViec { get; set; } = string.Empty;
        public decimal SoGioUocTinh { get; set; }
        public string DoUuTien { get; set; } = "Trung binh";
        public int? MaNguoiPhuTrach { get; set; }
    }

    public class AiUserDataDto
    {
        public int MaNguoiDung { get; set; }
        public string HoTen { get; set; } = string.Empty;
        public int SoNamKinhNghiem { get; set; }

        // Tổng giờ task active của user trong cùng project + sprint với task đang xét.
        // Giá trị này lấy từ view dbo.v_Workload_NhanSu_Sprint, không lấy từ NguoiDung.KhoiLuongHienTai.
        public decimal KhoiLuongHienTai { get; set; }

        // Sức chứa tối đa trong 1 sprint, lấy từ NguoiDung.KhoiLuongToiDa.
        public decimal KhoiLuongToiDa { get; set; }

        // KhoiLuongHienTai / KhoiLuongToiDa, clamp từ 0 đến 1.
        public decimal PhanTramTai { get; set; }

        public decimal DiemChatLuongTrungBinh { get; set; }
    }

    public class StaffMatchSaveItemDto
    {
        public AiUserDataDto User { get; set; } = null!;
        public StaffMatchAiResponse AiResult { get; set; } = new();
    }

    public class RiskPredictionResultDto
    {
        public int MaDuBao { get; set; }
        public int MaDuAn { get; set; }
        public int? MaCongViec { get; set; }
        public int MaLoaiRuiRo { get; set; }
        public string TenMoHinh { get; set; } = string.Empty;
        public decimal XacSuatRuiRo { get; set; }
        public bool DuBaoTreHan { get; set; }
        public string MucDoRuiRo { get; set; } = string.Empty;
        public string? TacDongDuBao { get; set; }
        public string? KhuyenNghi { get; set; }
        public DateTime? NgayDuBao { get; set; }
    }

    public class StaffMatchResultDto
    {
        public int MaDeXuat { get; set; }
        public int MaCongViec { get; set; }
        public int MaNguoiDuocDeXuat { get; set; }
        public string HoTenNguoiDuocDeXuat { get; set; } = string.Empty;
        public string TenMoHinh { get; set; } = string.Empty;
        public decimal DiemPhuHop { get; set; }
        public decimal? DiemKyNang { get; set; }
        public decimal? DiemKhoiLuong { get; set; }
        public decimal? DiemKinhNghiem { get; set; }
        public string? LyDo { get; set; }
        public bool? DaChapNhan { get; set; }
        public DateTime? NgayTao { get; set; }
    }

    public class BottleneckResultDto
    {
        public int MaDiemNghen { get; set; }
        public int MaDuAn { get; set; }
        public int? MaCongViec { get; set; }
        public string KhuVucPhatHien { get; set; } = string.Empty;
        public string? NguyenNhan { get; set; }
        public string MucDoNghiemTrong { get; set; } = string.Empty;
        public int? SoNgayTreDuBao { get; set; }
        public string? KhuyenNghiAI { get; set; }
        public DateTime? NgayPhatHien { get; set; }
        public int SoTaskBiAnhHuongPhiaSau { get; set; }
        public double BottleneckScore { get; set; }
    }

    public class AssignmentComparisonRequestDto
    {
        public int ProjectId { get; set; }
        public int? SprintId { get; set; }
        public int NewTaskCount { get; set; }
        public decimal HoursPerTask { get; set; }
        public decimal UrgentPercent { get; set; }
    }

    public class AssignmentComparisonResultDto
    {
        public int ProjectId { get; set; }
        public int? SprintId { get; set; }
        public int ExistingTaskCount { get; set; }
        public decimal ExistingEstimatedHours { get; set; }
        public int ExistingAverageRiskPercent { get; set; }
        public int NewTaskCount { get; set; }
        public decimal HoursPerTask { get; set; }
        public decimal UrgentPercent { get; set; }
        public decimal TotalNewHours { get; set; }
        public AssignmentComparisonScenarioDto Traditional { get; set; } = new();
        public AssignmentComparisonScenarioDto AiOptimized { get; set; } = new();
        public int RiskReductionPercent { get; set; }
        public int DelayDaysReduced { get; set; }
        public System.Collections.Generic.IReadOnlyList<AssignmentComparisonSuggestionDto> Suggestions { get; set; }
            = Array.Empty<AssignmentComparisonSuggestionDto>();
        public string CalculationNote { get; set; } = string.Empty;
    }

    public class AssignmentComparisonScenarioDto
    {
        public string Scenario { get; set; } = string.Empty;
        public int RiskPercent { get; set; }
        public int DelayDays { get; set; }
        public decimal TotalAssignedHours { get; set; }
        public decimal AverageWorkloadHours { get; set; }
        public decimal MaxWorkloadPercent { get; set; }
        public int BalanceScore { get; set; }
        public decimal AverageMatchScore { get; set; }
        public System.Collections.Generic.IReadOnlyList<AssignmentComparisonWorkloadDto> Workloads { get; set; }
            = Array.Empty<AssignmentComparisonWorkloadDto>();
    }

    public class AssignmentComparisonWorkloadDto
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public decimal CurrentHours { get; set; }
        public decimal AddedHours { get; set; }
        public decimal ProjectedHours { get; set; }
        public decimal CapacityHours { get; set; }
        public decimal ProjectedLoadPercent { get; set; }
    }

    public class AssignmentComparisonSuggestionDto
    {
        public int SimulatedTaskIndex { get; set; }
        public string SimulatedTaskName { get; set; } = string.Empty;
        public int SuggestedUserId { get; set; }
        public string SuggestedUserName { get; set; } = string.Empty;
        public decimal EstimatedHours { get; set; }
        public bool IsUrgent { get; set; }
        public decimal MatchScore { get; set; }
        public decimal WorkloadScore { get; set; }
        public decimal ExperienceScore { get; set; }
        public string MatchLevel { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
    }

    public class AssignmentComparisonTaskDto
    {
        public int MaCongViec { get; set; }
        public DateOnly? NgayBatDau { get; set; }
        public DateOnly? HanChot { get; set; }
        public string? TrangThai { get; set; }
        public string? DoUuTien { get; set; }
        public int? TienDo { get; set; }
        public decimal? SoGioUocTinh { get; set; }
        public int? MaNguoiPhuTrach { get; set; }
    }
}

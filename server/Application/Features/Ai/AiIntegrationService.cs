using Application.Common.DTOs.Ai;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Application.Features.Ai
{
    public class AiIntegrationService : IAiIntegrationService
    {
        private const string LateRiskTypeName = "Tre han";
        private const string LateRiskDescription = "Rui ro cong viec co kha nang tre han";
        private const int AssignmentComparisonAiConcurrencyLimit = 4;

        private readonly IAiClient _aiClient;
        private readonly IAiPredictionRepository _repository;

        public AiIntegrationService(
            IAiClient aiClient,
            IAiPredictionRepository repository)
        {
            _aiClient = aiClient;
            _repository = repository;
        }

        public async Task<RiskPredictionResultDto> PredictTaskRiskAsync(
            int taskId,
            CancellationToken cancellationToken = default)
        {
            var task = await _repository.GetTaskDataAsync(taskId, cancellationToken);

            if (task == null)
            {
                throw new KeyNotFoundException("Không tìm thấy công việc.");
            }

            if (!task.MaNguoiPhuTrach.HasValue)
            {
                throw new InvalidOperationException("Công việc chưa có người phụ trách, không thể dự báo rủi ro.");
            }

            var user = await _repository.GetUserDataAsync(
                task.MaNguoiPhuTrach.Value,
                task.MaDuAn,
                task.MaSprint,
                cancellationToken);

            if (user == null)
            {
                throw new KeyNotFoundException("Không tìm thấy người phụ trách.");
            }

            var dependencyCount = await _repository.CountPreviousDependenciesAsync(
                taskId,
                cancellationToken);

            var aiRequest = new TaskRiskAiRequest
            {
                SoGioUocTinh = ToDouble(task.SoGioUocTinh),
                SoNamKinhNghiemNhanSu = user.SoNamKinhNghiem,

                // Field gửi sang ai_server giữ nguyên.
                // Giá trị này là tỷ lệ tải theo project + sprint, lấy từ view workload.
                KhoiLuongHienTaiNhanSu = ToDouble(user.PhanTramTai),

                SoCongViecPhuThuocTruoc = dependencyCount,
                DoUuTienEncoded = EncodePriority(task.DoUuTien)
            };

            var aiResult = await _aiClient.PredictRiskAsync(
                aiRequest,
                cancellationToken);

            var riskTypeId = await _repository.GetOrCreateRiskTypeAsync(
                LateRiskTypeName,
                LateRiskDescription,
                cancellationToken);

            return await _repository.SaveRiskPredictionAsync(
                task,
                riskTypeId,
                aiResult,
                cancellationToken);
        }

        public async Task<StaffMatchResultDto> MatchStaffAsync(
            int taskId,
            int userId,
            CancellationToken cancellationToken = default)
        {
            var task = await _repository.GetTaskDataAsync(taskId, cancellationToken);

            if (task == null)
            {
                throw new KeyNotFoundException("Không tìm thấy công việc.");
            }

            var match = await BuildStaffMatchSaveItemAsync(
                task,
                userId,
                cancellationToken);

            return await _repository.SaveStaffMatchAsync(
                task,
                match.User,
                match.AiResult,
                cancellationToken);
        }

        public async Task<IReadOnlyList<StaffMatchResultDto>> SuggestAssigneesAsync(
            int taskId,
            CancellationToken cancellationToken = default)
        {
            var task = await _repository.GetTaskDataAsync(taskId, cancellationToken);

            if (task == null)
            {
                throw new KeyNotFoundException("Không tìm thấy công việc.");
            }

            var userIds = await _repository.GetProjectMemberUserIdsAsync(
                task.MaDuAn,
                cancellationToken);

            if (userIds.Count == 0)
            {
                throw new InvalidOperationException("Dự án chưa có thành viên để đề xuất giao việc.");
            }

            var suggestions = new List<StaffMatchSaveItemDto>();

            foreach (var userId in userIds)
            {
                var suggestion = await BuildStaffMatchSaveItemAsync(
                    task,
                    userId,
                    cancellationToken);

                suggestions.Add(suggestion);
            }

            var orderedSuggestions = suggestions
                .OrderByDescending(x => x.AiResult.XacSuatHieuQua)
                .ToList();

            return await _repository.ReplaceStaffSuggestionsAsync(
                task,
                orderedSuggestions,
                cancellationToken);
        }

        public async Task<IReadOnlyList<BottleneckResultDto>> AnalyzeBottlenecksAsync(
            int topN,
            CancellationToken cancellationToken = default)
        {
            if (topN < 1 || topN > 100)
            {
                throw new ArgumentException("topN phải nằm trong khoảng 1 đến 100.");
            }

            var aiResults = await _aiClient.AnalyzeBottleneckAsync(
                topN,
                cancellationToken);

            return await _repository.SaveBottleneckResultsAsync(
                aiResults,
                cancellationToken);
        }

        public async Task<AssignmentComparisonResultDto> CompareAssignmentAsync(
            AssignmentComparisonRequestDto request,
            CancellationToken cancellationToken = default)
        {
            ValidateAssignmentComparisonRequest(request);

            var projectExists = await _repository.ProjectExistsAsync(
                request.ProjectId,
                cancellationToken);

            if (!projectExists)
            {
                throw new KeyNotFoundException("Không tìm thấy dự án.");
            }

            if (request.SprintId.HasValue)
            {
                var sprintValid = await _repository.SprintBelongsToProjectAsync(
                    request.SprintId.Value,
                    request.ProjectId,
                    cancellationToken);

                if (!sprintValid)
                {
                    throw new ArgumentException("Sprint không thuộc dự án đã chọn.");
                }
            }

            var memberIds = await _repository.GetProjectMemberUserIdsAsync(
                request.ProjectId,
                cancellationToken);

            if (memberIds.Count == 0)
            {
                throw new InvalidOperationException("Dự án chưa có thành viên để so sánh phân công.");
            }

            var users = await _repository.GetUsersDataAsync(
                memberIds,
                request.ProjectId,
                request.SprintId,
                cancellationToken);

            if (users.Count == 0)
            {
                throw new InvalidOperationException("Không tìm thấy nhân sự đang hoạt động trong dự án.");
            }

            var tasks = await _repository.GetAssignmentComparisonTasksAsync(
                request.ProjectId,
                request.SprintId,
                cancellationToken);

            var existingRisks = tasks
                .Select(CalculateInternalRisk)
                .ToList();

            var existingAverageRisk = existingRisks.Count == 0
                ? 0
                : (int)Math.Round(existingRisks.Average(), MidpointRounding.AwayFromZero);

            var existingEstimatedHours = tasks.Sum(x => x.SoGioUocTinh ?? 0m);
            var totalNewHours = request.NewTaskCount * request.HoursPerTask;
            var urgentRatio = request.UrgentPercent / 100m;
            var urgentTaskCount = (int)Math.Round(
                request.NewTaskCount * urgentRatio,
                MidpointRounding.AwayFromZero);

            urgentTaskCount = Math.Clamp(urgentTaskCount, 0, request.NewTaskCount);

            var traditionalAssignments = BuildTraditionalAssignments(
                users,
                request,
                urgentTaskCount);

            var traditional = BuildComparisonScenario(
                "Traditional",
                users,
                traditionalAssignments,
                existingAverageRisk,
                totalNewHours,
                urgentRatio,
                averageMatchScore: 0m,
                usesAiOptimization: false);

            using var aiMatchThrottle = new SemaphoreSlim(AssignmentComparisonAiConcurrencyLimit);

            var aiMatchTasks = users
                .Select(async user =>
                {
                    await aiMatchThrottle.WaitAsync(cancellationToken);

                    try
                    {
                        var aiRequest = new StaffMatchAiRequest
                        {
                            SoGioUocTinh = ToDouble(request.HoursPerTask),
                            PhanTramTaiNhanSu = ToDouble(user.PhanTramTai),
                            DiemChatLuongTrungBinhLichSu = ToDouble(user.DiemChatLuongTrungBinh)
                        };

                        var aiResult = await _aiClient.MatchStaffAsync(
                            aiRequest,
                            cancellationToken);

                        return new AssignmentUserMatchOption
                        {
                            User = user,
                            AiResult = aiResult,
                            MatchScore = ClampRatio((decimal)aiResult.XacSuatHieuQua)
                        };
                    }
                    finally
                    {
                        aiMatchThrottle.Release();
                    }
                })
                .ToList();

            var aiMatchOptions = await Task.WhenAll(aiMatchTasks);

            var aiAssignments = BuildAiOptimizedAssignments(
                users,
                aiMatchOptions,
                request,
                urgentTaskCount);

            var averageAiMatch = aiAssignments.Count == 0
                ? 0m
                : aiAssignments.Average(x => x.MatchScore);

            var aiOptimized = BuildComparisonScenario(
                "AI Optimized",
                users,
                aiAssignments,
                existingAverageRisk,
                totalNewHours,
                urgentRatio,
                averageAiMatch,
                usesAiOptimization: true);

            return new AssignmentComparisonResultDto
            {
                ProjectId = request.ProjectId,
                SprintId = request.SprintId,
                ExistingTaskCount = tasks.Count,
                ExistingEstimatedHours = Round2(existingEstimatedHours),
                ExistingAverageRiskPercent = existingAverageRisk,
                NewTaskCount = request.NewTaskCount,
                HoursPerTask = Round2(request.HoursPerTask),
                UrgentPercent = Round2(request.UrgentPercent),
                TotalNewHours = Round2(totalNewHours),
                Traditional = traditional,
                AiOptimized = aiOptimized,
                RiskReductionPercent = Math.Max(0, traditional.RiskPercent - aiOptimized.RiskPercent),
                DelayDaysReduced = Math.Max(0, traditional.DelayDays - aiOptimized.DelayDays),
                Suggestions = aiAssignments
                    .OrderBy(x => x.TaskIndex)
                    .Take(10)
                    .Select(ToAssignmentSuggestionDto)
                    .ToList(),
                CalculationNote = "API mô phỏng so sánh phân công. BE tính workload/risk/balance từ dữ liệu hiện có; AI Random Forest chỉ dùng ở bước chấm điểm phù hợp nhân sự cho task mô phỏng."
            };
        }

        private async Task<StaffMatchSaveItemDto> BuildStaffMatchSaveItemAsync(
            AiTaskDataDto task,
            int userId,
            CancellationToken cancellationToken)
        {
            var user = await _repository.GetUserDataAsync(
                userId,
                task.MaDuAn,
                task.MaSprint,
                cancellationToken);

            if (user == null)
            {
                throw new KeyNotFoundException("Không tìm thấy nhân sự.");
            }

            var aiRequest = new StaffMatchAiRequest
            {
                SoGioUocTinh = ToDouble(task.SoGioUocTinh),
                PhanTramTaiNhanSu = ToDouble(user.PhanTramTai),
                DiemChatLuongTrungBinhLichSu = ToDouble(user.DiemChatLuongTrungBinh)
            };

            var aiResult = await _aiClient.MatchStaffAsync(
                aiRequest,
                cancellationToken);

            return new StaffMatchSaveItemDto
            {
                User = user,
                AiResult = aiResult
            };
        }

        private static void ValidateAssignmentComparisonRequest(
            AssignmentComparisonRequestDto request)
        {
            if (request.ProjectId <= 0)
            {
                throw new ArgumentException("projectId không hợp lệ.");
            }

            if (request.SprintId.HasValue && request.SprintId.Value <= 0)
            {
                throw new ArgumentException("sprintId không hợp lệ.");
            }

            if (request.NewTaskCount < 1 || request.NewTaskCount > 100)
            {
                throw new ArgumentException("newTaskCount phải nằm trong khoảng 1 đến 100.");
            }

            if (request.HoursPerTask <= 0m || request.HoursPerTask > 200m)
            {
                throw new ArgumentException("hoursPerTask phải lớn hơn 0 và không vượt quá 200.");
            }

            if (request.UrgentPercent < 0m || request.UrgentPercent > 100m)
            {
                throw new ArgumentException("urgentPercent phải nằm trong khoảng 0 đến 100.");
            }
        }

        private static int CalculateInternalRisk(AssignmentComparisonTaskDto task)
        {
            return Application.Common.Utils.TaskRiskCalculator.Calculate(
                task.NgayBatDau,
                task.HanChot,
                task.TrangThai,
                task.DoUuTien,
                task.TienDo,
                task.SoGioUocTinh,
                task.MaNguoiPhuTrach);
        }

        private static IReadOnlyList<AssignmentSimulationItem> BuildTraditionalAssignments(
            IReadOnlyList<AiUserDataDto> users,
            AssignmentComparisonRequestDto request,
            int urgentTaskCount)
        {
            var orderedUsers = users
                .OrderBy(x => x.MaNguoiDung)
                .ToList();

            var assignments = new List<AssignmentSimulationItem>();

            for (var i = 0; i < request.NewTaskCount; i++)
            {
                var user = orderedUsers[i % orderedUsers.Count];

                assignments.Add(new AssignmentSimulationItem
                {
                    TaskIndex = i + 1,
                    User = user,
                    EstimatedHours = request.HoursPerTask,
                    IsUrgent = i < urgentTaskCount
                });
            }

            return assignments;
        }

        private static IReadOnlyList<AssignmentSimulationItem> BuildAiOptimizedAssignments(
            IReadOnlyList<AiUserDataDto> users,
            IReadOnlyList<AssignmentUserMatchOption> matchOptions,
            AssignmentComparisonRequestDto request,
            int urgentTaskCount)
        {
            var addedHoursByUser = users.ToDictionary(
                x => x.MaNguoiDung,
                _ => 0m);

            var assignments = new List<AssignmentSimulationItem>();

            for (var i = 0; i < request.NewTaskCount; i++)
            {
                var selected = matchOptions
                    .OrderByDescending(x =>
                    {
                        var projectedRatio = CalculateProjectedLoadRatio(
                            x.User,
                            addedHoursByUser[x.User.MaNguoiDung] + request.HoursPerTask);

                        return x.MatchScore - (projectedRatio * 0.30m);
                    })
                    .ThenBy(x => x.User.MaNguoiDung)
                    .First();

                addedHoursByUser[selected.User.MaNguoiDung] += request.HoursPerTask;

                assignments.Add(new AssignmentSimulationItem
                {
                    TaskIndex = i + 1,
                    User = selected.User,
                    EstimatedHours = request.HoursPerTask,
                    IsUrgent = i < urgentTaskCount,
                    MatchScore = selected.MatchScore,
                    AiResult = selected.AiResult
                });
            }

            return assignments;
        }

        private static AssignmentComparisonScenarioDto BuildComparisonScenario(
            string scenario,
            IReadOnlyList<AiUserDataDto> users,
            IReadOnlyList<AssignmentSimulationItem> assignments,
            int existingAverageRisk,
            decimal totalNewHours,
            decimal urgentRatio,
            decimal averageMatchScore,
            bool usesAiOptimization)
        {
            var addedHoursByUser = assignments
                .GroupBy(x => x.User.MaNguoiDung)
                .ToDictionary(
                    x => x.Key,
                    x => x.Sum(item => item.EstimatedHours));

            var workloads = users
                .Select(user =>
                {
                    var addedHours = addedHoursByUser.TryGetValue(user.MaNguoiDung, out var value)
                        ? value
                        : 0m;

                    var capacity = GetCapacityHours(user);
                    var projectedHours = user.KhoiLuongHienTai + addedHours;
                    var projectedLoadRatio = capacity <= 0m
                        ? 0m
                        : projectedHours / capacity;

                    return new AssignmentComparisonWorkloadDto
                    {
                        UserId = user.MaNguoiDung,
                        FullName = user.HoTen,
                        CurrentHours = Round2(user.KhoiLuongHienTai),
                        AddedHours = Round2(addedHours),
                        ProjectedHours = Round2(projectedHours),
                        CapacityHours = Round2(capacity),
                        ProjectedLoadPercent = Round2(projectedLoadRatio * 100m)
                    };
                })
                .OrderByDescending(x => x.ProjectedLoadPercent)
                .ToList();

            var balanceScore = CalculateBalanceScore(workloads);
            var totalCapacity = workloads.Sum(x => x.CapacityHours);
            var newLoadPressure = totalCapacity <= 0m
                ? 0m
                : ClampRatio(totalNewHours / totalCapacity);

            var overloadShare = workloads.Count == 0
                ? 0m
                : (decimal)workloads.Count(x => x.ProjectedLoadPercent > 100m) / workloads.Count;

            var imbalance = 1m - (balanceScore / 100m);

            var riskScore = usesAiOptimization
                ? (0.40m * existingAverageRisk)
                    + (18m * newLoadPressure)
                    + (16m * urgentRatio)
                    + (18m * imbalance)
                    + (10m * overloadShare)
                    - (20m * averageMatchScore)
                : (0.45m * existingAverageRisk)
                    + (25m * newLoadPressure)
                    + (22m * urgentRatio)
                    + (28m * imbalance)
                    + (15m * overloadShare);

            var riskPercent = ClampPercent(riskScore);
            var maxLoadRatio = workloads.Count == 0
                ? 0m
                : workloads.Max(x => x.ProjectedLoadPercent) / 100m;

            var overloadDelay = Math.Max(0m, maxLoadRatio - 1m) * 4m;
            var delayDays = Math.Clamp(
                (int)Math.Ceiling((riskPercent / 25m) + overloadDelay),
                0,
                30);

            return new AssignmentComparisonScenarioDto
            {
                Scenario = scenario,
                RiskPercent = riskPercent,
                DelayDays = delayDays,
                TotalAssignedHours = Round2(totalNewHours),
                AverageWorkloadHours = workloads.Count == 0
                    ? 0m
                    : Round2(workloads.Average(x => x.ProjectedHours)),
                MaxWorkloadPercent = workloads.Count == 0
                    ? 0m
                    : Round2(workloads.Max(x => x.ProjectedLoadPercent)),
                BalanceScore = balanceScore,
                AverageMatchScore = Round2(averageMatchScore),
                Workloads = workloads
            };
        }

        private static AssignmentComparisonSuggestionDto ToAssignmentSuggestionDto(
            AssignmentSimulationItem assignment)
        {
            var projectedRatio = CalculateProjectedLoadRatio(
                assignment.User,
                assignment.EstimatedHours);

            var workloadScore = 1m - ClampRatio(projectedRatio);
            var aiResult = assignment.AiResult;

            return new AssignmentComparisonSuggestionDto
            {
                SimulatedTaskIndex = assignment.TaskIndex,
                SimulatedTaskName = $"Task mô phỏng #{assignment.TaskIndex}",
                SuggestedUserId = assignment.User.MaNguoiDung,
                SuggestedUserName = assignment.User.HoTen,
                EstimatedHours = Round2(assignment.EstimatedHours),
                IsUrgent = assignment.IsUrgent,
                MatchScore = Round2(assignment.MatchScore),
                WorkloadScore = Round2(workloadScore),
                ExperienceScore = Round2(assignment.User.SoNamKinhNghiem),
                MatchLevel = string.IsNullOrWhiteSpace(aiResult?.MucDoPhuHop)
                    ? "Khong xac dinh"
                    : aiResult.MucDoPhuHop.Trim(),
                Reason = BuildAssignmentComparisonReason(assignment, workloadScore)
            };
        }

        private static string BuildAssignmentComparisonReason(
            AssignmentSimulationItem assignment,
            decimal workloadScore)
        {
            var aiReason = assignment.AiResult?.NguyenNhan;
            var reason = string.IsNullOrWhiteSpace(aiReason)
                ? "AI chấm điểm dựa trên giờ task, tải hiện tại và điểm chất lượng lịch sử."
                : aiReason.Trim();

            return $"{reason} Điểm tải còn rảnh: {workloadScore:P0}. Điểm chất lượng lịch sử: {assignment.User.DiemChatLuongTrungBinh:0.##}/10.";
        }

        private static int CalculateBalanceScore(
            IReadOnlyList<AssignmentComparisonWorkloadDto> workloads)
        {
            if (workloads.Count <= 1)
            {
                return 100;
            }

            var loadRatios = workloads
                .Select(x => x.ProjectedLoadPercent / 100m)
                .ToList();

            var average = loadRatios.Average();
            var variance = loadRatios
                .Average(x => Math.Pow((double)(x - average), 2));

            var standardDeviation = Math.Sqrt(variance);

            return Math.Clamp(
                (int)Math.Round(100 - (standardDeviation * 100), MidpointRounding.AwayFromZero),
                0,
                100);
        }

        private static decimal CalculateProjectedLoadRatio(
            AiUserDataDto user,
            decimal addedHours)
        {
            var capacity = GetCapacityHours(user);

            if (capacity <= 0m)
            {
                return 0m;
            }

            return (user.KhoiLuongHienTai + addedHours) / capacity;
        }

        private static decimal GetCapacityHours(AiUserDataDto user)
        {
            return user.KhoiLuongToiDa <= 0m
                ? 40m
                : user.KhoiLuongToiDa;
        }

        private static decimal ClampRatio(decimal value)
        {
            return Math.Clamp(value, 0m, 1m);
        }

        private static int ClampPercent(decimal value)
        {
            return Math.Clamp(
                (int)Math.Round(value, MidpointRounding.AwayFromZero),
                0,
                100);
        }

        private static decimal Round2(int value)
        {
            return Math.Round((decimal)value, 2);
        }

        private static decimal Round2(decimal value)
        {
            return Math.Round(value, 2);
        }

        private static int EncodePriority(string? priority)
        {
            return priority switch
            {
                "Thap" => 0,
                "Trung binh" => 1,
                "Cao" => 2,
                "Khan cap" => 3,
                _ => 1
            };
        }

        private static double ToDouble(decimal value)
        {
            return Convert.ToDouble(value);
        }

        private sealed class AssignmentUserMatchOption
        {
            public AiUserDataDto User { get; set; } = null!;
            public StaffMatchAiResponse AiResult { get; set; } = new();
            public decimal MatchScore { get; set; }
        }

        private sealed class AssignmentSimulationItem
        {
            public int TaskIndex { get; set; }
            public AiUserDataDto User { get; set; } = null!;
            public decimal EstimatedHours { get; set; }
            public bool IsUrgent { get; set; }
            public decimal MatchScore { get; set; }
            public StaffMatchAiResponse? AiResult { get; set; }
        }
    }
}

import { ChangeDetectorRef, Component, NgZone, OnDestroy, OnInit } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { catchError, finalize, forkJoin, of } from 'rxjs';
import {
  AssignmentComparisonRequest,
  AssignmentComparisonResult,
  AssignmentComparisonScenario,
  AssignmentComparisonSuggestion,
  AssignmentComparisonWorkload,
} from '../../models/ai';
import { LookupItemDto, UserLookupDto } from '../../models/lookups.model';
import { Task } from '../../models/task';
import { AiService } from '../../services/ai';
import { LookupService } from '../../services/lookup.service';
import { TaskService } from '../../services/task';

interface DeveloperLoad {
  id: number;
  name: string;
  role: string;
  currentTasks: number;
  currentHours: number;
  currentRisk: number;
}

interface CompareResult {
  id: 'traditional' | 'ai';
  method: string;
  subtitle: string;
  totalHours: number;
  averageLoad: number;
  riskScore: number;
  predictedDelayDays: number;
  balanceScore: number;
  averageMatchScore?: number;
  description: string;
}

interface WorkloadBar {
  id: number;
  name: string;
  role: string;
  currentHours: number;
  addedHours: number;
  projectedHours: number;
  capacityHours: number;
  percent: number;
  statusLabel: string;
  statusClass: 'low' | 'medium' | 'high' | 'danger';
}

interface AiAssignment {
  taskName: string;
  developer: string;
  developerRole: string;
  estimatedHours: number;
  riskAfterAssign: number;
  confidence: number;
  workloadBefore: number;
  workloadAfter: number;
  reason: string;
  factors: string[];
  matchLevel: string;
  matchScore?: number;
  modelName?: string;
  aiReason?: string | null;
  skillScore?: number | null;
  workloadScore?: number | null;
  experienceScore?: number | null;
}

@Component({
  selector: 'app-assignment-compare',
  imports: [FormsModule],
  templateUrl: './assignment-compare.html',
  styleUrl: './assignment-compare.scss',
})
export class AssignmentCompare implements OnInit, OnDestroy {
  projects: LookupItemDto[] = [];
  users: UserLookupDto[] = [];
  tasks: Task[] = [];

  selectedProjectId = 0;
  newTaskCount = 5;
  hoursPerTask = 8;
  urgentPercent = 40;
  message = 'Dang tai du lieu nen tu backend API...';
  dataWarning = '';
  isLoading = false;
  isAiSuggestionLoading = false;
  selectedAssignment: AiAssignment | null = null;
  hasLoadedInitialData = false;
  hasLoadedAiSuggestions = false;

  developerLoads: DeveloperLoad[] = [];
  compareResults: CompareResult[] = [];
  aiAssignments: AiAssignment[] = [];
  traditionalWorkloads: WorkloadBar[] = [];
  aiWorkloads: WorkloadBar[] = [];
  comparisonResult: AssignmentComparisonResult | null = null;

  private comparisonDebounceHandle: ReturnType<typeof setTimeout> | null = null;
  private comparisonRequestSeq = 0;

  constructor(
    private lookupService: LookupService,
    private aiService: AiService,
    private taskService: TaskService,
    private cdr: ChangeDetectorRef,
    private ngZone: NgZone
  ) {}

  ngOnInit(): void {
    this.loadData();
  }

  ngOnDestroy(): void {
    if (this.comparisonDebounceHandle) {
      clearTimeout(this.comparisonDebounceHandle);
    }
  }

  onScenarioChanged(): void {
    this.normalizeInputs();
    this.selectedAssignment = null;
    this.buildDeveloperLoads();

    if (!this.hasLoadedInitialData) {
      return;
    }

    this.message = 'Dang gui kich ban so sanh len backend...';
    this.queueAssignmentComparison();
    this.refreshUi();
  }

  loadData(): void {
    this.isLoading = true;
    this.hasLoadedInitialData = false;
    this.message = 'Dang tai du lieu nen tu backend API...';

    forkJoin({
      projects: this.lookupService.getProjects(),
      users: this.lookupService.getUsers().pipe(catchError(() => of([] as UserLookupDto[]))),
      tasks: this.taskService.getTaskViews({ pageNumber: 1, pageSize: 300 }).pipe(catchError(() => of([] as Task[]))),
    }).subscribe({
      next: ({ projects, users, tasks }) => {
        this.projects = projects;
        this.users = users;
        this.tasks = tasks;
        this.selectedProjectId = this.selectedProjectId || projects[0]?.id || 0;
        this.hasLoadedInitialData = true;
        this.isLoading = false;
        this.buildDeveloperLoads();

        if (!this.selectedProjectId) {
          this.dataWarning = 'Chua co du an de goi API so sanh AI.';
          this.message = '';
          this.resetComputedData();
          return;
        }

        this.loadAiAnalysis();
      },
      error: () => {
        this.projects = [];
        this.users = [];
        this.tasks = [];
        this.hasLoadedInitialData = false;
        this.isLoading = false;
        this.message = 'Chua tai duoc du lieu API. Kiem tra backend port 49261 roi mo lai trang So sanh AI.';
        this.resetComputedData();
      },
    });
  }

  recalculate(): void {
    this.loadAiAnalysis();
  }

  get displayedTraditionalWorkloads(): WorkloadBar[] {
    return this.getCompactWorkloads(this.traditionalWorkloads);
  }

  get displayedAiWorkloads(): WorkloadBar[] {
    return this.getCompactWorkloads(this.aiWorkloads);
  }

  get hiddenTraditionalWorkloadCount(): number {
    return Math.max(0, this.traditionalWorkloads.length - this.displayedTraditionalWorkloads.length);
  }

  get hiddenAiWorkloadCount(): number {
    return Math.max(0, this.aiWorkloads.length - this.displayedAiWorkloads.length);
  }

  get displayedDeveloperLoads(): DeveloperLoad[] {
    return this.getTopDevelopers(this.developerLoads);
  }

  get hiddenDeveloperCount(): number {
    return Math.max(0, this.developerLoads.length - this.displayedDeveloperLoads.length);
  }

  get selectedProjectName(): string {
    return this.projects.find((project) => project.id === Number(this.selectedProjectId))?.name ?? 'Chua chon du an';
  }

  get currentProjectTaskCount(): number {
    return this.comparisonResult?.existingTaskCount ?? this.getProjectTasks().length;
  }

  get totalNewHours(): number {
    return this.comparisonResult?.totalNewHours ?? this.newTaskCount * this.hoursPerTask;
  }

  get traditionalResult(): CompareResult | undefined {
    return this.compareResults.find((result) => result.id === 'traditional');
  }

  get aiResult(): CompareResult | undefined {
    return this.compareResults.find((result) => result.id === 'ai');
  }

  get improvementText(): string {
    if (this.comparisonResult) {
      return `Phuong an co ho tro AI giam rui ro ${this.riskReduction}% va rut ngan ${this.delaySaved} ngay tre du bao.`;
    }

    return 'Can goi API so sanh cua backend de tinh before/after theo du lieu that.';
  }

  get riskReduction(): number {
    return Math.max(0, Math.round(this.comparisonResult?.riskReductionPercent ?? 0));
  }

  get delaySaved(): number {
    return Math.max(0, Math.round(this.comparisonResult?.delayDaysReduced ?? 0));
  }

  loadAiAnalysis(): void {
    if (this.isLoading || this.isAiSuggestionLoading) return;

    if (!this.hasLoadedInitialData) {
      this.message = 'Du lieu nen chua san sang. Vui long cho he thong tai xong Projects, Tasks va Nhan su.';
      return;
    }

    if (!this.selectedProjectId) {
      this.dataWarning = 'Vui long chon du an truoc khi phan tich.';
      return;
    }

    if (this.comparisonDebounceHandle) {
      clearTimeout(this.comparisonDebounceHandle);
      this.comparisonDebounceHandle = null;
    }

    this.runAssignmentComparison();
  }

  openExplanation(assignment?: AiAssignment): void {
    this.selectedAssignment = assignment ?? this.aiAssignments[0] ?? null;
    this.refreshUi();
  }

  closeExplanation(): void {
    this.selectedAssignment = null;
    this.refreshUi();
  }

  applyAiPlan(): void {
    this.message = 'Phuong an dang la mo phong tu API so sanh cua backend, chua cap nhat nguoi phu trach task that.';
    window.setTimeout(() => (this.message = ''), 3500);
  }

  getRiskLevel(score: number): string {
    if (score >= 70) return 'Cao';
    if (score >= 45) return 'Trung binh';
    return 'Thap';
  }

  getRiskClass(score: number): 'low' | 'medium' | 'high' | 'danger' {
    if (score >= 75) return 'danger';
    if (score >= 55) return 'high';
    if (score >= 35) return 'medium';
    return 'low';
  }

  getGaugeBackground(score: number): string {
    const safeScore = this.clamp(Math.round(score), 0, 100);
    const color = safeScore >= 75 ? '#dc2626' : safeScore >= 55 ? '#f97316' : safeScore >= 35 ? '#f59e0b' : '#16a34a';
    return `conic-gradient(${color} 0deg ${safeScore * 1.8}deg, #e5e7eb ${safeScore * 1.8}deg 180deg, transparent 180deg 360deg)`;
  }

  getWorkloadWidth(percent: number): string {
    return `${this.clamp(Math.round(percent), 4, 100)}%`;
  }

  trackByAssignment(index: number, assignment: AiAssignment): string {
    return `${assignment.taskName}-${assignment.developer}-${index}`;
  }

  private queueAssignmentComparison(delayMs = 450): void {
    if (this.comparisonDebounceHandle) {
      clearTimeout(this.comparisonDebounceHandle);
    }

    this.comparisonRequestSeq++;
    this.comparisonDebounceHandle = setTimeout(() => {
      this.comparisonDebounceHandle = null;
      this.runAssignmentComparison();
    }, delayMs);
  }

  private runAssignmentComparison(): void {
    this.normalizeInputs();
    const requestSeq = ++this.comparisonRequestSeq;
    const payload: AssignmentComparisonRequest = {
      projectId: Number(this.selectedProjectId),
      sprintId: null,
      newTaskCount: this.newTaskCount,
      hoursPerTask: this.hoursPerTask,
      urgentPercent: this.urgentPercent,
    };

    this.isAiSuggestionLoading = true;
    this.hasLoadedAiSuggestions = true;
    this.dataWarning = '';
    this.message = 'Dang goi API so sanh phan cong tu backend...';
    this.refreshUi();

    this.aiService
      .compareAssignment(payload)
      .pipe(
        finalize(() => {
          if (requestSeq !== this.comparisonRequestSeq) return;

          this.ngZone.run(() => {
            this.isAiSuggestionLoading = false;
            this.cdr.detectChanges();
          });
        })
      )
      .subscribe({
        next: (result) => {
          if (requestSeq !== this.comparisonRequestSeq) return;

          this.ngZone.run(() => {
            this.applyComparisonResult(result);
            this.message = '';
            this.cdr.detectChanges();
          });
        },
        error: (error) => {
          if (requestSeq !== this.comparisonRequestSeq) return;

          this.ngZone.run(() => {
            this.handleComparisonError(error);
            this.cdr.detectChanges();
          });
        },
      });
  }

  private applyComparisonResult(result: AssignmentComparisonResult): void {
    this.comparisonResult = result;
    this.newTaskCount = result.newTaskCount;
    this.hoursPerTask = result.hoursPerTask;
    this.urgentPercent = result.urgentPercent;

    this.compareResults = [
      this.mapScenarioToCompareResult(
        'traditional',
        'Phan cong truyen thong',
        'PM tu chia theo kinh nghiem',
        result.traditional,
        'Ket qua do backend tinh dua tren workload hien tai va kich ban giao viec truyen thong.'
      ),
      this.mapScenarioToCompareResult(
        'ai',
        'Phan cong co ho tro AI',
        'BE dung diem AI staff matching',
        result.aiOptimized,
        'Backend goi AI cham diem phu hop nhan su, sau do mo phong workload va risk sau phan cong.'
      ),
    ];

    this.traditionalWorkloads = this.mapWorkloads(result.traditional.workloads);
    this.aiWorkloads = this.mapWorkloads(result.aiOptimized.workloads);
    this.aiAssignments = result.suggestions.map((item) => this.mapSuggestion(item, result.aiOptimized.riskPercent));
    this.selectedAssignment = null;
    this.dataWarning = '';
  }

  private handleComparisonError(error: { status?: number; error?: { message?: string; detail?: string } }): void {
    this.comparisonResult = null;
    this.compareResults = [];
    this.traditionalWorkloads = [];
    this.aiWorkloads = [];
    this.aiAssignments = [];
    this.selectedAssignment = null;

    if (error?.status === 503) {
      this.message = 'Khong the goi AI server de phan tich phuong an toi uu. Vui long kiem tra ai_server.';
      return;
    }

    this.message =
      error?.error?.message ||
      error?.error?.detail ||
      'Chua goi duoc API so sanh AI. Kiem tra backend va thu lai.';
  }

  private mapScenarioToCompareResult(
    id: 'traditional' | 'ai',
    method: string,
    subtitle: string,
    scenario: AssignmentComparisonScenario,
    description: string
  ): CompareResult {
    return {
      id,
      method,
      subtitle,
      totalHours: Math.round(scenario.totalAssignedHours),
      averageLoad: Math.round(scenario.averageWorkloadHours),
      riskScore: Math.round(scenario.riskPercent),
      predictedDelayDays: Math.round(scenario.delayDays),
      balanceScore: Math.round(scenario.balanceScore),
      averageMatchScore: id === 'ai' ? this.toPercent(scenario.averageMatchScore) : undefined,
      description,
    };
  }

  private mapWorkloads(workloads: AssignmentComparisonWorkload[]): WorkloadBar[] {
    return workloads.map((item) => {
      const percent = this.clamp(Math.round(item.projectedLoadPercent), 0, 100);

      return {
        id: item.userId,
        name: item.fullName || `Nhan su #${item.userId}`,
        role: '',
        currentHours: Math.round(item.currentHours),
        addedHours: Math.round(item.addedHours),
        projectedHours: Math.round(item.projectedHours),
        capacityHours: Math.round(item.capacityHours),
        percent,
        statusClass: this.getWorkloadStatusClass(percent),
        statusLabel: this.getWorkloadStatusLabel(percent),
      };
    });
  }

  private mapSuggestion(item: AssignmentComparisonSuggestion, scenarioRiskPercent: number): AiAssignment {
    const matchScore = this.toPercent(item.matchScore);
    const workloadScore = this.toPercent(item.workloadScore);
    const experienceScore = Math.round(Number(item.experienceScore) || 0);
    const workloadBefore = this.findCurrentHours(item.suggestedUserId);
    const workloadAfter = workloadBefore + Math.round(item.estimatedHours);
    const factors = [
      item.reason || 'Backend chua tra ly do chi tiet.',
      `Diem phu hop AI: ${matchScore}%`,
      `Diem tai/con ranh: ${workloadScore}%`,
      `Kinh nghiem: ${experienceScore}`,
      `Muc phu hop: ${item.matchLevel || 'N/A'}`,
      item.isUrgent ? 'Task mo phong thuoc nhom khan cap.' : 'Task mo phong khong thuoc nhom khan cap.',
    ];

    return {
      taskName: item.simulatedTaskName || `Task mo phong #${item.simulatedTaskIndex}`,
      developer: item.suggestedUserName || `Nhan su #${item.suggestedUserId}`,
      developerRole: item.matchLevel || 'Nhan su duoc AI de xuat',
      estimatedHours: Math.round(item.estimatedHours),
      riskAfterAssign: Math.round(scenarioRiskPercent),
      confidence: matchScore,
      workloadBefore,
      workloadAfter,
      reason: item.reason || 'De xuat lay tu API so sanh phan cong cua backend.',
      factors,
      matchLevel: item.matchLevel || 'N/A',
      matchScore,
      modelName: 'Assignment Comparison API',
      aiReason: item.reason,
      skillScore: null,
      workloadScore,
      experienceScore,
    };
  }

  private resetComputedData(): void {
    this.comparisonResult = null;
    this.developerLoads = [];
    this.compareResults = [];
    this.aiAssignments = [];
    this.traditionalWorkloads = [];
    this.aiWorkloads = [];
    this.refreshUi();
  }

  private normalizeInputs(): void {
    this.newTaskCount = this.clamp(Math.round(Number(this.newTaskCount) || 1), 1, 100);
    this.hoursPerTask = this.clamp(Math.round(Number(this.hoursPerTask) || 8), 1, 200);
    this.urgentPercent = this.clamp(Math.round(Number(this.urgentPercent) || 0), 0, 100);
  }

  private buildDeveloperLoads(): void {
    const projectTasks = this.getProjectTasks();
    const developers = this.users.filter((user) => this.isDeveloperRole(user.vaiTro));

    this.developerLoads = developers.map((user) => {
      const assignedTasks = projectTasks.filter((task) => task.assigneeId === user.id || task.assignee === user.hoTen);
      const currentHours = Math.round(
        assignedTasks.reduce((sum, task) => sum + (task.estimatedHours ?? this.hoursPerTask), 0)
      );
      const currentRisk = assignedTasks.length
        ? Math.round(assignedTasks.reduce((sum, task) => sum + task.riskScore, 0) / assignedTasks.length)
        : 0;

      return {
        id: user.id,
        name: user.hoTen,
        role: user.vaiTro,
        currentTasks: assignedTasks.length,
        currentHours,
        currentRisk,
      };
    });
  }

  private getProjectTasks(): Task[] {
    if (!this.selectedProjectId) return this.tasks;
    return this.tasks.filter((task) => task.projectId === Number(this.selectedProjectId));
  }

  private isDeveloperRole(role?: string | null): boolean {
    const normalized = (role || '').toLowerCase();
    return normalized.includes('lap trinh') || normalized.includes('developer') || normalized.includes('lập trình');
  }

  private findCurrentHours(userId: number): number {
    const workload =
      this.aiWorkloads.find((item) => item.id === userId) ||
      this.traditionalWorkloads.find((item) => item.id === userId);

    if (workload) return workload.currentHours;

    return this.developerLoads.find((item) => item.id === userId)?.currentHours ?? 0;
  }

  private toPercent(value: number | string): number {
    const numeric = Number(value) || 0;
    const percent = numeric <= 1 ? numeric * 100 : numeric;
    return this.clamp(Math.round(percent), 0, 100);
  }

  private getTopDevelopers(developers: DeveloperLoad[]): DeveloperLoad[] {
    if (developers.length <= 10) return developers;

    return [...developers]
      .sort((a, b) => b.currentHours - a.currentHours || b.currentTasks - a.currentTasks || b.currentRisk - a.currentRisk)
      .slice(0, 10);
  }

  private getCompactWorkloads(workloads: WorkloadBar[]): WorkloadBar[] {
    if (workloads.length <= 5) return workloads;

    return [...workloads]
      .sort((a, b) => b.projectedHours - a.projectedHours || b.percent - a.percent)
      .slice(0, 5);
  }

  private getWorkloadStatusClass(percent: number): 'low' | 'medium' | 'high' | 'danger' {
    if (percent >= 95) return 'danger';
    if (percent >= 78) return 'high';
    if (percent >= 55) return 'medium';
    return 'low';
  }

  private getWorkloadStatusLabel(percent: number): string {
    if (percent >= 95) return 'Qua tai';
    if (percent >= 78) return 'Cao';
    if (percent >= 55) return 'On dinh';
    return 'Con ranh';
  }

  private refreshUi(): void {
    this.cdr.markForCheck();
    window.setTimeout(() => {
      try {
        this.cdr.detectChanges();
      } catch {
        // Component may have been destroyed while a request was in flight.
      }
    }, 0);
  }

  private clamp(value: number, min: number, max: number): number {
    return Math.min(max, Math.max(min, value));
  }
}

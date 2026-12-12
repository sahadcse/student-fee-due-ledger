import { useCallback, useEffect, useMemo, useState } from 'react';
import { api, extractErrorMessage } from './api/client';
import type { BranchDto, ProgramDto } from './api/types';
import { AlertBanner } from './components/AlertBanner';
import { BranchDueReportScreen } from './screens/BranchDueReportScreen';
import { DailyCollectionScreen } from './screens/DailyCollectionScreen';
import { EnrollmentScreen } from './screens/EnrollmentScreen';
import { SetupScreen } from './screens/SetupScreen';
import { StudentLedgerScreen } from './screens/StudentLedgerScreen';
import { StudentListScreen } from './screens/StudentListScreen';

type ActiveTab =
  | 'enrollment'
  | 'students'
  | 'ledger'
  | 'collections'
  | 'due-report'
  | 'setup';

const ACTIVE_BRANCH_STORAGE_KEY = 'ledger_active_branch_id';

export function App() {
  const [branches, setBranches] = useState<BranchDto[]>([]);
  const [programs, setPrograms] = useState<ProgramDto[]>([]);
  const [activeBranchId, setActiveBranchId] = useState<string>(
    () => localStorage.getItem(ACTIVE_BRANCH_STORAGE_KEY) ?? ''
  );
  const [activeTab, setActiveTab] = useState<ActiveTab>('students');
  const [selectedStudentId, setSelectedStudentId] = useState<string | null>(null);
  const [mobileMenuOpen, setMobileMenuOpen] = useState(false);

  const [bootstrapLoading, setBootstrapLoading] = useState(true);
  const [bootstrapError, setBootstrapError] = useState<string | null>(null);

  const syncActiveBranchSelection = useCallback(
    (fetchedBranches: BranchDto[], preferredId?: string) => {
      if (fetchedBranches.length === 0) {
        setActiveBranchId('');
        localStorage.removeItem(ACTIVE_BRANCH_STORAGE_KEY);
        return;
      }

      setActiveBranchId((current) => {
        const candidate = preferredId || current;
        const matched = fetchedBranches.find((b) => b.id === candidate);
        const chosen = matched ? matched.id : fetchedBranches[0].id;
        localStorage.setItem(ACTIVE_BRANCH_STORAGE_KEY, chosen);
        return chosen;
      });
    },
    []
  );

  const reloadBranches = useCallback(
    async (newlyCreatedId?: string) => {
      const list = await api.getBranches();
      setBranches(list);
      syncActiveBranchSelection(list, newlyCreatedId);
    },
    [syncActiveBranchSelection]
  );

  const reloadPrograms = useCallback(async () => {
    const list = await api.getPrograms();
    setPrograms(list);
  }, []);

  const loadBootstrapData = useCallback(async () => {
    setBootstrapLoading(true);
    setBootstrapError(null);
    try {
      const [branchList, programList] = await Promise.all([
        api.getBranches(),
        api.getPrograms(),
      ]);
      setBranches(branchList);
      setPrograms(programList);
      syncActiveBranchSelection(branchList);

      // If database has no branches or programs yet, guide user straight to Setup tab
      if (branchList.length === 0 || programList.length === 0) {
        setActiveTab('setup');
      }
    } catch (err) {
      setBootstrapError(extractErrorMessage(err));
    } finally {
      setBootstrapLoading(false);
    }
  }, [syncActiveBranchSelection]);

  useEffect(() => {
    void loadBootstrapData();
  }, [loadBootstrapData]);

  const activeBranch = useMemo(
    () => branches.find((b) => b.id === activeBranchId) ?? null,
    [branches, activeBranchId]
  );

  const handleSelectBranch = (branchId: string) => {
    setActiveBranchId(branchId);
    localStorage.setItem(ACTIVE_BRANCH_STORAGE_KEY, branchId);
  };

  const handleOpenStudentLedger = (studentId: string) => {
    setSelectedStudentId(studentId);
    setActiveTab('ledger');
    setMobileMenuOpen(false);
  };

  const handleSelectTab = (tabId: ActiveTab) => {
    setActiveTab(tabId);
    setMobileMenuOpen(false);
  };

  const navTabs: { id: ActiveTab; label: string; hidden?: boolean }[] = [
    { id: 'students', label: 'Student তালিকা' },
    { id: 'enrollment', label: 'ভর্তি (Enrollment)' },
    {
      id: 'ledger',
      label: 'Student Details & Ledger',
      hidden: !selectedStudentId && activeTab !== 'ledger',
    },
    { id: 'collections', label: 'দৈনিক Collection' },
    { id: 'due-report', label: 'Branch Due Report' },
    { id: 'setup', label: 'Setup (Branches & Programs)' },
  ];

  const visibleTabs = navTabs.filter((t) => !t.hidden);
  const currentTabLabel =
    visibleTabs.find((t) => t.id === activeTab)?.label ?? 'Navigation';

  return (
    <div className="min-h-screen flex flex-col bg-slate-50 text-slate-900">
      {/* Global Top Active Cashier Branch Bar */}
      <header className="bg-slate-900 text-white border-b border-slate-800 sticky top-0 z-20 shadow-sm">
        <div className="max-w-7xl mx-auto px-4 py-3 flex flex-col lg:flex-row lg:items-center lg:justify-between gap-3">
          <div className="flex items-center justify-between gap-3">
            <div>
              <h1 className="text-base sm:text-lg font-extrabold tracking-tight">
                Student Fee &amp; Due Ledger
              </h1>
              <p className="text-[11px] text-slate-300">
                Multi-Branch Accounting &amp; Receipt Ledger • Timezone: Asia/Dhaka (BDT / UTC+6)
              </p>
            </div>
          </div>

          {/* Active Cashier Branch Selector */}
          <div className="w-full lg:w-auto flex flex-col sm:flex-row sm:items-center justify-between gap-2 bg-slate-800/90 border border-slate-700 rounded-md px-3 py-2">
            {branches.length > 0 && activeBranch ? (
              <>
                <div className="text-xs min-w-0">
                  <span className="text-slate-300">Active Branch: </span>
                  <strong className="text-emerald-400 font-mono break-words">
                    [{activeBranch.branchCode} - {activeBranch.name}]
                  </strong>
                  <span className="hidden sm:inline text-slate-400 ml-1.5">
                    (All enrollments &amp; payments record under this branch)
                  </span>
                </div>
                <select
                  aria-label="Select Active Cashier Branch"
                  value={activeBranch.id}
                  onChange={(e) => handleSelectBranch(e.target.value)}
                  className="w-full sm:w-auto sm:ml-2 bg-slate-950 text-white border border-slate-600 rounded px-2.5 py-1.5 sm:py-1 text-xs font-semibold focus:outline-none focus:ring-2 focus:ring-emerald-400"
                >
                  {branches.map((b) => (
                    <option key={b.id} value={b.id}>
                      {b.branchCode} - {b.name}
                    </option>
                  ))}
                </select>
              </>
            ) : (
              <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-amber-300">
                <span>
                  কোনো শাখা নেই (No branches yet — create a branch in Setup first)
                </span>
                <button
                  type="button"
                  onClick={() => handleSelectTab('setup')}
                  className="px-2.5 py-1 bg-amber-400 text-slate-950 font-bold rounded hover:bg-amber-300 shrink-0"
                >
                  + Create Branch
                </button>
              </div>
            )}
          </div>
        </div>

        {/* Top Tab Navigation (Collapsible Mobile Menu < md, Horizontal Bar >= md) */}
        <nav className="bg-white text-slate-800 border-t border-slate-200">
          {/* Mobile Navigation Bar & Stacked Drawer (< md) */}
          <div className="md:hidden">
            <div className="px-4 py-2.5 flex items-center justify-between gap-2">
              <div className="text-xs font-bold text-slate-900 truncate">
                <span className="text-slate-500 font-medium mr-1">পাতা:</span>
                {currentTabLabel}
              </div>
              <button
                type="button"
                aria-expanded={mobileMenuOpen}
                aria-label="Toggle navigation menu"
                onClick={() => setMobileMenuOpen((open) => !open)}
                className="px-3 py-1.5 text-xs font-bold rounded border border-slate-300 bg-slate-100 text-slate-900 hover:bg-slate-200 shrink-0"
              >
                {mobileMenuOpen ? '✕ Close' : '☰ Menu'}
              </button>
            </div>

            {mobileMenuOpen && (
              <div className="border-t border-slate-200 bg-white divide-y divide-slate-100">
                {visibleTabs.map((tab) => {
                  const isActive = activeTab === tab.id;
                  return (
                    <button
                      key={tab.id}
                      type="button"
                      onClick={() => handleSelectTab(tab.id)}
                      className={`w-full px-4 py-3 text-left text-sm font-bold flex items-center justify-between transition ${
                        isActive
                          ? 'bg-slate-900 text-white'
                          : 'text-slate-700 hover:bg-slate-50'
                      }`}
                    >
                      <span>{tab.label}</span>
                      {isActive && <span className="text-xs text-emerald-400">●</span>}
                    </button>
                  );
                })}
              </div>
            )}
          </div>

          {/* Desktop Horizontal Tab Bar (md and up) */}
          <div className="hidden md:flex max-w-7xl mx-auto px-4 items-center gap-1 flex-wrap">
            {visibleTabs.map((tab) => {
              const isActive = activeTab === tab.id;
              return (
                <button
                  key={tab.id}
                  type="button"
                  onClick={() => handleSelectTab(tab.id)}
                  className={`px-4 py-3 text-sm font-bold whitespace-nowrap border-b-2 transition ${
                    isActive
                      ? 'border-slate-900 text-slate-950 bg-slate-100/70'
                      : 'border-transparent text-slate-600 hover:text-slate-900 hover:bg-slate-50'
                  }`}
                >
                  {tab.label}
                </button>
              );
            })}
          </div>
        </nav>
      </header>

      {/* Main Content Container */}
      <main className="max-w-7xl w-full mx-auto px-4 py-6 flex-1 space-y-4">
        {bootstrapError && (
          <div className="space-y-2">
            <AlertBanner
              type="error"
              title="সার্ভার সংযোগ ত্রুটি (Backend Connection Error)"
              message={bootstrapError}
            />
            <button
              type="button"
              onClick={() => void loadBootstrapData()}
              className="px-4 py-2 bg-slate-900 text-white text-xs font-semibold rounded hover:bg-slate-800"
            >
              ↻ পুনরায় সংযোগ চেষ্টা করুন (Retry Connection)
            </button>
          </div>
        )}

        {bootstrapLoading && branches.length === 0 && !bootstrapError ? (
          <div className="bg-white border border-slate-200 rounded-lg p-8 text-center text-sm text-slate-600">
            অ্যাপ্লিকেশন ডেটা লোড হচ্ছে...
          </div>
        ) : (
          <>
            {activeTab === 'setup' && (
              <SetupScreen
                branches={branches}
                programs={programs}
                onBranchesChanged={reloadBranches}
                onProgramsChanged={reloadPrograms}
              />
            )}

            {activeTab === 'enrollment' && (
              <EnrollmentScreen
                activeBranch={activeBranch}
                programs={programs}
                onGoToSetup={() => setActiveTab('setup')}
                onOpenStudentLedger={handleOpenStudentLedger}
              />
            )}

            {activeTab === 'students' && (
              <StudentListScreen
                onOpenStudentLedger={handleOpenStudentLedger}
                onGoToEnrollment={() => setActiveTab('enrollment')}
              />
            )}

            {activeTab === 'ledger' &&
              (selectedStudentId ? (
                <StudentLedgerScreen
                  studentId={selectedStudentId}
                  activeBranch={activeBranch}
                  onBackToList={() => setActiveTab('students')}
                />
              ) : (
                <div className="bg-white border border-slate-200 rounded-lg p-6 text-sm text-slate-700 space-y-3">
                  <p>লেজার দেখার জন্য তালিকা থেকে একজন শিক্ষার্থী নির্বাচন করুন।</p>
                  <button
                    type="button"
                    onClick={() => setActiveTab('students')}
                    className="px-4 py-2 bg-slate-900 text-white text-xs font-semibold rounded"
                  >
                    Student তালিকায় যান →
                  </button>
                </div>
              ))}

            {activeTab === 'collections' && (
              <DailyCollectionScreen
                branches={branches}
                activeBranch={activeBranch}
                onOpenStudentLedger={handleOpenStudentLedger}
                onGoToSetup={() => setActiveTab('setup')}
              />
            )}

            {activeTab === 'due-report' && (
              <BranchDueReportScreen
                branches={branches}
                activeBranch={activeBranch}
                onGoToSetup={() => setActiveTab('setup')}
              />
            )}
          </>
        )}
      </main>
    </div>
  );
}

import { StrictMode } from "react";
import { EstimateRedirect, JobTabRedirect } from "./pages/JobRedirects";
import { createRoot } from "react-dom/client";
import { BrowserRouter, Navigate, Route, Routes } from "react-router-dom";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import "@fontsource/dm-sans/400.css";
import "@fontsource/dm-sans/500.css";
import "@fontsource/dm-sans/600.css";
import "@fontsource/dm-sans/700.css";
import "@fontsource/archivo-black/400.css";
import "./styles.css";
import { App, SignInPage } from "./Shell";
import { HomePage } from "./pages/Home";
import { JobsPage } from "./pages/Jobs";
import { CheckInPage, NewJobPage, OldWizardRedirect } from "./pages/NewJob";
import { BoardPage } from "./pages/Board";
import { LivePage } from "./pages/Live";
import { EstimatesPage } from "./pages/Estimates";
import { MyJobPage, MyJobsPage } from "./pages/MyJobs";
import { StaffPage } from "./pages/Staff";
import { PurchasingPage } from "./pages/Purchasing";
import { StoresPage } from "./pages/Stores";
import { PaintPage } from "./pages/Paint";
import { LettersPage } from "./pages/Letters";
import { JobPage } from "./pages/Job";
import { PanelsPage } from "./pages/Panels";
import { SettingsPage } from "./pages/Settings";
import { InventoryPage } from "./pages/Inventory";
import { PrintRoutes } from "./pages/Print";
import { CustomerPage, CustomersPage } from "./pages/Customers";
import { FinancePage } from "./pages/Finance";
import { FinanceJobPage } from "./pages/FinanceJob";
import { InvoicePage, InvoicesPage } from "./pages/Invoices";
import { CashFlowPage, ExpensesPage, OutstandingPage, PettyCashPage } from "./pages/MoneyReports";

const queries = new QueryClient({
  defaultOptions: { queries: { retry: 1, refetchOnWindowFocus: true, staleTime: 15_000 } },
});

// If the browser shows this page again from its back and forward cache (for example Back after signing out),
// load it fresh so the session is checked again.
window.addEventListener("pageshow", (e) => { if (e.persisted) window.location.reload(); });

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <QueryClientProvider client={queries}>
      <BrowserRouter>
        <Routes>
          <Route path="print/*" element={<PrintRoutes />} />
          <Route path="sign-in" element={<SignInPage />} />
          <Route element={<App />}>
            <Route index element={<HomePage />} />
            <Route path="jobs" element={<JobsPage />} />
            <Route path="jobs/new" element={<NewJobPage />} />
            <Route path="jobs/new/:id/photos" element={<OldWizardRedirect />} />
            <Route path="jobs/new/:id/inspection" element={<OldWizardRedirect />} />
            <Route path="jobs/:id/check-in" element={<CheckInPage />} />
            <Route path="estimates" element={<EstimatesPage />} />
            <Route path="customers" element={<CustomersPage />} />
            <Route path="customers/:id" element={<CustomerPage />} />
            <Route path="workshop" element={<BoardPage />} />
            <Route path="live" element={<LivePage />} />
            <Route path="my" element={<MyJobsPage />} />
            <Route path="my/:sectionId" element={<MyJobPage />} />
            <Route path="staff" element={<StaffPage />} />
            <Route path="purchasing" element={<PurchasingPage />} />
            <Route path="purchasing/:jobId" element={<JobTabRedirect tab="parts" param="jobId" />} />
            <Route path="stores" element={<StoresPage />} />
            <Route path="paint" element={<PaintPage />} />
            <Route path="jobs/:id/costing" element={<JobTabRedirect tab="costing" />} />
            <Route path="jobs/:id/letters" element={<LettersPage />} />
            <Route path="jobs/:id" element={<JobPage />} />
            <Route path="jobs/:id/panels" element={<PanelsPage />} />
            <Route path="jobs/:id/work-order" element={<JobTabRedirect tab="work" />} />
            <Route path="jobs/:id/inventory" element={<InventoryPage />} />
            <Route path="estimates/:id" element={<EstimateRedirect />} />
            <Route path="settings" element={<SettingsPage />} />
            <Route path="invoices" element={<InvoicesPage />} />
            <Route path="invoices/:id" element={<InvoicePage />} />
            <Route path="expenses" element={<ExpensesPage />} />
            <Route path="petty-cash" element={<PettyCashPage />} />
            <Route path="outstanding" element={<OutstandingPage />} />
            <Route path="accounts" element={<CashFlowPage />} />
            <Route path="finance" element={<FinancePage />} />
            <Route path="finance/jobs/:id" element={<FinanceJobPage />} />
            <Route path="repaints" element={<Navigate to="/jobs" replace />} />
            <Route path="reports" element={<Navigate to="/finance" replace />} />
            <Route path="*" element={<div className="empty">This page does not exist.</div>} />
          </Route>
        </Routes>
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
);

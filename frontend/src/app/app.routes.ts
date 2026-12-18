import { Routes } from '@angular/router';

import { adminGuard } from '../shared/auth/admin.guard';

export const routes: Routes = [
  {
    path: '',
    loadComponent: () =>
      import('../pages/public-redemption/ui/public-redemption.page').then(
        (m) => m.PublicRedemptionPage,
      ),
  },
  {
    path: 'admin',
    canActivate: [adminGuard],
    loadComponent: () =>
      import('./shells/admin-shell/admin-shell.component').then((m) => m.AdminShellComponent),
    children: [
      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'customer-create',
      },
      {
        path: 'customer-create',
        loadComponent: () =>
          import('../features/customer-profile-form/ui/customer-profile-form.component').then(
            (m) => m.CustomerProfileFormComponent,
          ),
      },
      {
        path: 'customers',
        loadChildren: () =>
          import('../pages/admin-customers/admin-customers.routes').then(
            (m) => m.ADMIN_CUSTOMERS_ROUTES,
          ),
      },
      {
        path: 'certificates',
        loadComponent: () =>
          import('../pages/admin-certificates/ui/admin-certificates.page').then(
            (m) => m.AdminCertificatesPage,
          ),
      },
      {
        path: 'certificates/history',
        loadComponent: () =>
          import('../pages/admin-certificates/ui/admin-certificate-history.page').then(
            (m) => m.AdminCertificateHistoryPage,
          ),
      },
      {
        path: 'service',
        loadChildren: () =>
          import('../pages/admin-service/admin-service.routes').then(
            (m) => m.ADMIN_SERVICE_ROUTES,
          ),
      },
    ],
  },
  {
    path: 'scanner-survey',
    canActivate: [adminGuard],
    loadComponent: () =>
      import('../pages/scanner-survey/ui/legacy-scanner-survey-redirect.page').then(
        (m) => m.LegacyScannerSurveyRedirectPage,
      ),
  },
];

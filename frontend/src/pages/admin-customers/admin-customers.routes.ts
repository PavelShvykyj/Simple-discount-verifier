import { Routes } from '@angular/router';

export const ADMIN_CUSTOMERS_ROUTES: Routes = [
  {
    path: '',
    loadComponent: () =>
      import('../../features/customer-profile-form/ui/customer-profile-form.component').then(
        (m) => m.CustomerProfileFormComponent,
      ),
  },
  {
    path: 'list',
    loadComponent: () =>
      import('./ui/admin-customers.page').then((m) => m.AdminCustomersPage),
  },
];

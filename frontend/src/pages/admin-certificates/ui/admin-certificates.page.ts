import { Component } from '@angular/core';
import { IonButtons, IonContent, IonHeader, IonTitle, IonToolbar } from '@ionic/angular/standalone';

import { ThemeModeSelectorComponent } from '../../../shared/theme/ui/theme-mode-selector.component';

@Component({
  selector: 'app-admin-certificates-page',
  imports: [IonButtons, IonContent, IonHeader, IonTitle, IonToolbar, ThemeModeSelectorComponent],
  templateUrl: './admin-certificates.page.html',
})
export class AdminCertificatesPage {}

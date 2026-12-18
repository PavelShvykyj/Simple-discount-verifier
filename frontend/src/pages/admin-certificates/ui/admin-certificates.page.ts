import { Component, computed } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  IonButton,
  IonButtons,
  IonCol,
  IonContent,
  IonGrid,
  IonHeader,
  IonIcon,
  IonInput,
  IonRow,
  IonTitle,
  IonToolbar,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import { searchOutline } from 'ionicons/icons';

import { ThemeModeSelectorComponent } from '../../../shared/theme/ui/theme-mode-selector.component';

@Component({
  selector: 'app-admin-certificates-page',
  imports: [
    IonButton,
    IonButtons,
    IonCol,
    IonContent,
    IonGrid,
    IonHeader,
    IonIcon,
    IonInput,
    IonRow,
    IonTitle,
    IonToolbar,
    ReactiveFormsModule,
    RouterLink,
    ThemeModeSelectorComponent,
  ],
  templateUrl: './admin-certificates.page.html',
  styles: `
    ion-content {
      --background: var(--app-page-background);
    }
  `,
})
export class AdminCertificatesPage {
  protected readonly code = new FormControl('', { nonNullable: true });
  private readonly codeValue = toSignal(this.code.valueChanges, { initialValue: '' });
  protected readonly historyQueryParams = computed(() => ({
    code: this.codeValue().trim() || null,
  }));

  constructor() {
    addIcons({ searchOutline });
  }
}

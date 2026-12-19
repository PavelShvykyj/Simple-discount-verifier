import { DOCUMENT, DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  ElementRef,
  afterRenderEffect,
  computed,
  effect,
  inject,
  signal,
  viewChild,
  viewChildren,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, Validators } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import {
  IonBackButton,
  IonButton,
  IonButtons,
  IonCol,
  IonContent,
  IonGrid,
  IonHeader,
  IonIcon,
  IonItem,
  IonLabel,
  IonList,
  IonNote,
  IonRefresher,
  IonRefresherContent,
  IonRow,
  IonSpinner,
  IonText,
  IonTitle,
  IonToolbar,
} from '@ionic/angular/standalone';
import { addIcons } from 'ionicons';
import {
  businessOutline,
  documentTextOutline,
  personOutline,
  receiptOutline,
  warningOutline,
} from 'ionicons/icons';
import { distinctUntilChanged, map } from 'rxjs';

import { AdminCertificatesApi } from '../../../entities/certificate/api/admin-certificates.api';
import { CertificateVisibleCodePipe } from '../../../entities/certificate/utils/certificate-visible-code.pipe';
import {
  createCertificateCode,
  createVisibleCertificateCode,
  parseScannableCertificateCode,
  parseVisibleCertificateCode,
} from '../../../entities/certificate/model/certificate-code';
import {
  CertificateAllowedTransitions,
  CertificateState,
  CertificateStatus,
} from '../../../entities/certificate/model/certificate.types';
import { PagedDataSource } from '../../../shared/lib/data-source/paged-data-source';
import { ThemeModeSelectorComponent } from '../../../shared/theme/ui/theme-mode-selector.component';
import { CertificateNumberInputComponent } from './certificate-number-input.component';
import {
  certificateStateLabels,
  describeCertificateDetails,
  describeCertificateHistory,
} from '../model/certificate-history-entries';

type HistoryError = 'invalidCode' | 'notFound' | 'invalidCursor' | 'unavailable';

const historyIcons: Record<CertificateStatus, string> = {
  AtBranch: 'business-outline',
  WithCustomer: 'person-outline',
  WithWaiter: 'receipt-outline',
};

@Component({
  selector: 'app-admin-certificate-history-page',
  imports: [
    IonBackButton,
    IonButton,
    IonButtons,
    IonCol,
    IonContent,
    IonGrid,
    IonHeader,
    IonIcon,
    IonItem,
    IonLabel,
    IonList,
    IonNote,
    IonRefresher,
    IonRefresherContent,
    IonRow,
    IonSpinner,
    IonText,
    IonTitle,
    IonToolbar,
    CertificateVisibleCodePipe,
    CertificateNumberInputComponent,
    ThemeModeSelectorComponent,
  ],
  providers: [DatePipe],
  templateUrl: './admin-certificate-history.page.html',
  styleUrl: './admin-certificates.page.scss',
})
export class AdminCertificateHistoryPage {
  private readonly api = inject(AdminCertificatesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  private readonly datePipe = inject(DatePipe);
  private readonly current = signal<CertificateState | null>(null);
  private readonly policy = signal<CertificateAllowedTransitions | null>(null);
  private readonly pagination = signal<{
    from: number;
    trigger: HTMLElement;
    restart?: true;
  } | null>(null);
  private readonly historyRows = viewChildren('historyRow', { read: ElementRef<HTMLElement> });
  private readonly paginationEnd = viewChild<ElementRef<HTMLElement>>('paginationEnd');
  private readonly summaryHeading = viewChild<ElementRef<HTMLElement>>('summaryHeading');
  private readonly historyError = viewChild<ElementRef<HTMLElement>>('historyError');
  private readonly dataSource = new PagedDataSource<CertificateState, string, HistoryError>({
    pageSize: 50,
    loadPage: ({ query, continuationToken }) =>
      this.api.history(query, continuationToken).pipe(
        map((page) => {
          if (continuationToken === null) {
            this.current.set(page.current);
          } else if (this.current()?.stateVersion !== page.current.stateVersion) {
            this.historyChanged.set(true);
          }

          this.policy.set(page.allowedTransitions ?? null);
          return { items: page.items, continuationToken: page.nextCursor };
        }),
      ),
    mapError: (error: unknown) => {
      if (error instanceof HttpErrorResponse) {
        switch (error.error?.error?.code) {
          case 'invalid_request':
            return 'invalidCode';
          case 'certificate_not_found':
            return 'notFound';
          case 'invalid_cursor':
            return 'invalidCursor';
        }
      }


      return 'unavailable';
    },
  });
  private readonly activeRefresher = signal<HTMLIonRefresherElement | null>(null);

  protected readonly prefilledCode = signal('');
  protected readonly historyBatchControl = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.pattern(/^\d{1,2}$/), Validators.min(1)],
  });
  protected readonly historyNumberControl = new FormControl('', {
    nonNullable: true,
    validators: [Validators.required, Validators.pattern(/^\d{4,6}$/), Validators.min(1000)],
  });
  private readonly historyBatchEvent = toSignal(
    this.historyBatchControl.events.pipe(takeUntilDestroyed(this.destroyRef)),
  );
  private readonly historyNumberEvent = toSignal(
    this.historyNumberControl.events.pipe(takeUntilDestroyed(this.destroyRef)),
  );
  protected readonly historyCode = computed(() => {
    this.historyBatchEvent();
    this.historyNumberEvent();
    return createCertificateCode(this.historyBatchControl.value, this.historyNumberControl.value);
  });
  protected readonly historyInputDisabled = computed(() => this.historyCode() === null);
  protected readonly historyInputHelperText = computed(() => {
    return 'Введіть або проскануйте код сертифіката.';
  });
  protected readonly historyInputErrorText = computed(() => {
    this.historyNumberEvent();
    return this.historyNumberControl.hasError('min')
      ? 'Номер сертифіката має бути не менше 1000.'
      : '';
  });
  protected readonly historyChanged = signal(false);
  protected readonly appendMessage = signal('');
  private readonly view = this.dataSource.connect();
  protected readonly currentState = computed(() => {
    const current = this.current();
    return (
      current && {
        ...current,
        label: certificateStateLabels[current.state],
        details: describeCertificateDetails(current),
      }
    );
  });
  protected readonly isPolicyUnavailable = computed(() => this.policy() === null);
  protected readonly rows = computed(() => {
    const entries = describeCertificateHistory(this.view().items, this.policy());

    return entries.map((entry, index) => {
      const newer = entries[index - 1];
      const from = entry.disallowedFrom;
      return {
        stateVersion: entry.stateVersion,
        title: entry.title,
        icon: historyIcons[entry.state],
        effectiveAtUtc: entry.effectiveAtUtc,
        dateLabel: this.datePipe.transform(entry.effectiveAtUtc, 'dd.MM.yyyy HH:mm'),
        details: entry.details,
        previousTransitionId: newer?.disallowedFrom
          ? `certificate-transition-${newer.stateVersion}`
          : null,
        transition: from
          ? {
              id: `certificate-transition-${entry.stateVersion}`,
              text: `Перехід «${certificateStateLabels[from]}» → «${certificateStateLabels[entry.state]}» заборонено поточними правилами.`,
            }
          : null,
      };
    });
  });
  protected readonly isSearchIdle = computed(() => this.view().status === 'idle');
  protected readonly isRefreshDisabled = computed(() => this.view().query === null);
  protected readonly isLoading = computed(() => this.view().status === 'loading');
  protected readonly isLoadingMore = computed(() => this.view().status === 'loadingMore');
  private readonly errorMessages: Record<HistoryError, string> = {
    invalidCode: 'Некоректний код сертифіката. Перевірте введений код.',
    notFound: 'Сертифікат не знайдено. Перевірте введений код.',
    invalidCursor: 'Не вдалося продовжити завантаження. Оновіть історію з початку.',
    unavailable: 'Не вдалося завантажити історію сертифіката.',
  };
  protected readonly errorMessage = computed(() => {
    const error = this.view().error;
    return error && this.errorMessages[error];
  });
  protected readonly canRetrySearch = computed(
    () => this.current() === null && this.view().error === 'unavailable',
  );
  protected readonly paginationEndText = computed(() => {
    const { continuationToken, status, items } = this.view();
    if (status !== 'success' || continuationToken !== null) {
      return null;
    }

    return items.length ? 'Кінець доступної історії' : 'Доступних записів немає.';
  });
  protected readonly paginationButton = computed(() => {
    const { continuationToken, error } = this.view();
    if (continuationToken === null) {
      return null;
    }

    const label =
      error === 'invalidCursor'
        ? 'Оновити історію'
        : error === 'unavailable'
          ? 'Повторити завантаження'
          : 'Показати ще';
    return { label, ariaDisabled: this.isLoadingMore() ? 'true' : null };
  });

  constructor() {
    addIcons({
      businessOutline,
      documentTextOutline,
      personOutline,
      receiptOutline,
      warningOutline,
    });
    this.destroyRef.onDestroy(() => this.dataSource.disconnect());

    this.route.queryParamMap
      .pipe(
        map((params) => params.get('code')?.trim() ?? ''),
        distinctUntilChanged(),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((code) => {
        this.prefilledCode.set(code);
        const parts = parseVisibleCertificateCode(code) ?? parseScannableCertificateCode(code);
        const visibleCode = parts && createVisibleCertificateCode(parts.batch, parts.number);
        if (visibleCode !== null && visibleCode !== code) {
          this.setSearchCode(visibleCode);
          return;
        }

        this.historyBatchControl.setValue(parts?.batch ?? '');
        this.historyNumberControl.setValue(parts?.number ?? '');
        if (code) {
          this.loadHistory(parts?.code ?? code);
        } else {
          this.resetHistory();
          this.dataSource.reset();
        }
      });

    effect(() => {
      const refresher = this.activeRefresher();

      if (refresher !== null && !this.isLoading()) {
        this.activeRefresher.set(null);
        void refresher.complete();
      }
    });

    afterRenderEffect(() => this.finishPagination());
  }

  private loadHistory(code: string, trigger?: HTMLElement): void {
    this.resetHistory();
    if (trigger) {
      this.pagination.set({ from: 0, trigger, restart: true });
    }
    this.dataSource.load(code);
  }

  private resetHistory(): void {
    this.current.set(null);
    this.policy.set(null);
    this.historyChanged.set(false);
    this.pagination.set(null);
    this.appendMessage.set('');
  }

  protected setSearchCode(code: string | null): void {
    if ((code ?? '') === this.prefilledCode()) {
      return;
    }

    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { code },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  protected submitCertificateNumber(): void {
    const visibleCode = createVisibleCertificateCode(
      this.historyBatchControl.value,
      this.historyNumberControl.value,
    );
    if (visibleCode !== null) {
      this.setSearchCode(visibleCode);
    }
  }

  protected continueHistory(event: Event): void {
    if (this.view().error === 'invalidCursor') {
      this.retrySearch(event);
      return;
    }

    if (this.isLoadingMore()) {
      return;
    }

    this.appendMessage.set('');
    this.pagination.set({
      from: this.view().items.length,
      trigger: event.currentTarget as HTMLElement,
    });
    this.dataSource.loadMore();
  }

  protected refreshHistory(event: CustomEvent): void {
    const code = this.view().query;
    const refresher = event.target as HTMLIonRefresherElement;

    if (code === null) {
      void refresher.complete();
      return;
    }

    this.activeRefresher.set(refresher);
    this.loadHistory(code);
  }

  protected retrySearch(event: Event): void {
    const code = this.view().query;

    if (code !== null) {
      this.loadHistory(code, event.currentTarget as HTMLElement);
    }
  }

  private finishPagination(): void {
    const pending = this.pagination();
    if (pending === null || this.isLoading() || this.isLoadingMore()) {
      return;
    }

    this.pagination.set(null);
    const view = this.view();
    const focused = this.document.activeElement;
    const mayMoveFocus = focused === pending.trigger || focused === this.document.body;
    if (view.status === 'success') {
      const added = view.items.length - pending.from;
      if (!pending.restart) {
        this.appendMessage.set(
          added > 0 ? `Додано записів: ${added}.` : 'Нових записів на цій сторінці немає.',
        );
      }
      if (mayMoveFocus) {
        const target =
          this.historyRows()[pending.from] ??
          this.paginationEnd() ??
          (pending.restart ? this.summaryHeading() : undefined);
        target?.nativeElement.focus();
      }
    } else if (pending.restart && mayMoveFocus) {
      this.historyError()?.nativeElement.focus();
    }
  }
}

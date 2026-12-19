namespace SimpleDiscountVerifier.Api.Domain.Certificates;

public enum CertificateStatus
{
    AtBranch,
    WithCustomer,
    WithWaiter
}

public abstract record CertificateState
{
    private CertificateState() { }

    public abstract CertificateStatus Status { get; }

    public sealed record AtBranch(string? BranchCode = null, string? BranchName = null) : CertificateState
    {
        public override CertificateStatus Status => CertificateStatus.AtBranch;
    }

    public sealed record WithCustomer(
        string CustomerPhone,
        string CustomerName,
        IReadOnlyList<CertificateAnswer>? Answers = null) : CertificateState
    {
        public override CertificateStatus Status => CertificateStatus.WithCustomer;
    }

    public sealed record WithWaiter(
        string BranchCode,
        string BranchName,
        string WaiterCode,
        string WaiterName,
        string? ReceiptNumber = null) : CertificateState
    {
        public override CertificateStatus Status => CertificateStatus.WithWaiter;
    }
}

public sealed record CertificateAnswer(string Code, string Value);

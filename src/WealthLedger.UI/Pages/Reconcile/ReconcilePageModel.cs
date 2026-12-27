using WealthLedger.Application.Evidence;
using WealthLedger.Application.Reconciliation;
using WealthLedger.UI.Presentation;

namespace WealthLedger.UI.Pages.Reconcile;

/// <summary>
/// The Ready-household and sanitized failure handling shared by the
/// Reconcile pages.
/// </summary>
public abstract class ReconcilePageModel : ReadyPageModel
{
    protected ReconcilePageModel(
        ReadyHouseholdResolver householdResolver,
        UiText text)
        : base(householdResolver, text)
    {
    }

    protected void AddFormError(EvidenceException exception)
        => AddFormError(
            ReconcileErrorText.ResourceKey(exception.ErrorCode),
            ReconcileErrorText.StatusCode(exception.Category));

    protected void AddFormError(ReconciliationException exception)
        => AddFormError(
            ReconcileErrorText.ResourceKey(exception.ErrorCode),
            ReconcileErrorText.StatusCode(exception.Category));

    protected static bool IsNavigationCode(string errorCode)
        => errorCode is EvidenceErrorCodes.PageSizeInvalid
            or EvidenceErrorCodes.CursorInvalid
            or EvidenceErrorCodes.CursorScopeMismatch
            or ReconciliationErrorCodes.PageSizeInvalid
            or ReconciliationErrorCodes.CursorInvalid
            or ReconciliationErrorCodes.CursorScopeMismatch;
}

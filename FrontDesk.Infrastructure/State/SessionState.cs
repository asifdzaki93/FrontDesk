using FrontDesk.Core.Contracts;
using FrontDesk.Core.Models;

namespace FrontDesk.Infrastructure.State;

public sealed class SessionState : ISessionState
{
    public UserSession? CurrentUser { get; set; }
    public ActiveShiftInfo? ActiveShift { get; set; }
    public StoreRuntimeSettings StoreSettings { get; set; } = new();
    public TerminalSettings Terminal { get; set; } = new();

    public bool IsAuthenticated => CurrentUser is not null && !string.IsNullOrWhiteSpace(CurrentUser.Token);

    public void Clear()
    {
        CurrentUser = null;
        ActiveShift = null;
    }
}


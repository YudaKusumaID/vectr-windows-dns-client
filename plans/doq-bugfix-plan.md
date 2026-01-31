# DoQ Connection Bug Fix Plan

## Overview
This document details the bugs found in `DoqClient.cs` causing intermittent connection errors and provides step-by-step implementation instructions.

---

## Bug Analysis Summary

### 1. CRITICAL: Race Condition in `QueryRawAsync`
**Location:** Line 196-199 in `DoqClient.cs`
**Problem:**
```csharp
// Line 196
if (_connection == null)
{
    TriggerBackgroundReconnect(cancellationToken);
    throw new InvalidOperationException("DoQ not connected, reconnecting in background");
}

// Line 202 - NullReferenceException can occur here
await using var stream = await _connection.OpenOutboundStreamAsync(...)
```
- `_connection` is checked without a lock
- Another thread can set `_connection = null` between check and use
- Results in `NullReferenceException`

**Fix:** Wrap connection access in a reader lock pattern

---

### 2. CRITICAL: Missing Connection Liveness Validation
**Location:** Line 196
**Problem:**
- Code only checks `if (_connection == null)`
- QUIC connections can become stale/broken without being null
- Attempting to open streams on dead connections causes `QuicException`

**Fix:** Add a helper method to validate connection state:
```csharp
private bool IsConnectionHealthy()
{
    return _connection != null && 
           !_connection.ClosedByPeer && 
           !_connection.CloseReceived;
}
```

---

### 3. HIGH: Background Reconnect Race
**Location:** Lines 237-260
**Problem:**
- `_isReconnecting` flag accessed without locks
- Multiple threads can enter `TriggerBackgroundReconnect` simultaneously
- Can spawn multiple reconnect tasks

**Fix:** Add lock around reconnect flag check and use `Interlocked.CompareExchange`:
```csharp
private int _reconnectingState = 0; // 0 = not reconnecting, 1 = reconnecting

private void TriggerBackgroundReconnect(CancellationToken cancellationToken)
{
    if (Interlocked.CompareExchange(ref _reconnectingState, 1, 0) != 0)
        return; // Already reconnecting
    
    _ = Task.Run(async () =>
    {
        try { ... }
        finally { Interlocked.Exchange(ref _reconnectingState, 0); }
    });
}
```

---

### 4. MEDIUM: Stream Disposal Issues
**Location:** Line 202-212
**Problem:**
- `await using` may not dispose properly if exception occurs before stream is fully initialized
- Can leave dangling streams

**Fix:** Use try/finally with explicit disposal or ensure proper async disposal pattern:
```csharp
QuicStream? stream = null;
try
{
    stream = await _connection.OpenOutboundStreamAsync(...);
    // ... use stream
}
finally
{
    stream?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(1));
}
```

---

### 5. MEDIUM: No Connection Health Monitoring
**Location:** Throughout class
**Problem:**
- DoQ has no keepalive/ping mechanism
- Connections can silently timeout/go stale
- First query after idle period fails

**Fix:** Add a keepalive mechanism:
```csharp
private Timer? _keepaliveTimer;
private DateTime _lastActivity = DateTime.UtcNow;

// In ConnectAsync:
_keepaliveTimer = new Timer(_ => SendKeepalive(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));

private void SendKeepalive()
{
    if (DateTime.UtcNow - _lastActivity > TimeSpan.FromMinutes(2))
    {
        _ = Task.Run(async () => {
            try { await SendDnsPingAsync(); }
            catch { await HandleConnectionFailure(); }
        });
    }
}
```

---

### 6. LOW: Missing Exception Details in Error Handling
**Location:** Line 117-121
**Problem:**
- Error state set without preserving exception details
- Hard to debug connection failures

**Fix:** Add exception logging or store last error:
```csharp
private string? _lastError;
public string? LastError => _lastError;

catch (Exception ex)
{
    _lastError = $"{ex.GetType().Name}: {ex.Message}";
    SetState(DoqConnectionState.Error);
    throw;
}
```

---

## Implementation Order

1. **Fix race condition with reader/writer locks** (Critical)
2. **Add connection liveness validation** (Critical)
3. **Fix background reconnect race** (High)
4. **Add connection health monitoring** (Medium)
5. **Improve stream disposal** (Medium)
6. **Add better error logging** (Low)

---

## Code Structure Changes

### New Private Members to Add:
```csharp
private readonly ReaderWriterLockSlim _connectionLock = new();
private int _reconnectingState = 0;
private DateTime _lastActivity = DateTime.UtcNow;
private Timer? _keepaliveTimer;
private string? _lastError;
```

### Methods to Add:
```csharp
private bool IsConnectionHealthy()
private async Task SendKeepaliveAsync()
private void UpdateActivity()
```

### Methods to Modify:
```csharp
// ConnectAsync - Add keepalive timer initialization
// QueryRawAsync - Add connection validation and locking
// TriggerBackgroundReconnect - Use Interlocked instead of bool
// DisconnectAsync - Stop keepalive timer
// DisposeAsync - Dispose keepalive timer
```

---

## Testing Checklist

- [ ] Test concurrent queries under load
- [ ] Test connection failure recovery
- [ ] Test idle timeout behavior
- [ ] Test rapid connect/disconnect cycles
- [ ] Verify no NullReferenceException in logs
- [ ] Verify proper cleanup on dispose

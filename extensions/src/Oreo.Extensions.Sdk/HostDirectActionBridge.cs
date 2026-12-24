using System;
using Oreo.Extensions.Bindings.Operations;

namespace Oreo.Extensions;

/// <summary>
/// The one handwritten generic transport for OperationModel
/// <c>DirectHostAction</c> operations. Generated typed proxies perform argument
/// guards and mechanical operand encoding; this class only forwards the raw
/// action id, target word and value word to the existing Host <c>Action</c>
/// callback and maps its queued-only receipt. It deliberately contains no
/// operation names, ids, handle biases or packing branches: those come from
/// the operation declaration and generated codecs.
/// </summary>
internal sealed class HostDirectActionBridge : IDirectHostActionHost
{
    private readonly ExtensionContext _context;

    internal HostDirectActionBridge(ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <summary>
    /// Forwards one already-encoded invocation through the existing Host
    /// <c>Action</c> callback. Host status 0 yields a queued-only
    /// <see cref="DirectHostActionReceipt.Accepted"/> receipt carrying the raw
    /// host receipt value (1); the call never reports execution. A missing
    /// callback or any non-zero host status maps to the same typed Refused
    /// receipt as the legacy local-action bridge. Engine validation, queueing
    /// and safe-point application stay in the host/engine.
    /// </summary>
    public DirectHostActionReceipt Enqueue(DirectHostActionInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        if (invocation.RawActionId > int.MaxValue)
        {
            return DirectHostActionReceipt.Refused(
                OperationStatus.InvalidArgument,
                "The raw action id is outside the signed 32-bit Host.Action domain.");
        }
        if (!_context.TryAction(
                unchecked((int)invocation.RawActionId),
                invocation.Target,
                invocation.Value,
                out long receipt))
        {
            return DirectHostActionReceipt.Refused(
                OperationStatus.Refused,
                "The host rejected the queued action at the enqueue gate (callback unavailable or host status non-zero).");
        }
        return DirectHostActionReceipt.Accepted(unchecked((ulong)receipt));
    }
}

public sealed partial class ExtensionContext
{
    private HostDirectActionBridge? _directHostActionBridge;

    /// <summary>
    /// Generic SDK transport for generated <c>DirectHostAction</c> operation
    /// proxies. Pass this single stable host to a generated proxy such as
    /// <see cref="LocalActionProxy"/>; no per-operation SDK method or host
    /// property is added. The transport uses the same per-context Host
    /// <c>Action</c> callback, enqueue rules and queued-only receipt mapping
    /// as the existing handwritten local-action bridge.
    /// </summary>
    public IDirectHostActionHost DirectHostActionHost =>
        _directHostActionBridge ??= new HostDirectActionBridge(this);
}

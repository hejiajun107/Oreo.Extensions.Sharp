using System;
using System.Runtime.InteropServices;
using System.Text;
using Oreo.Extensions.Bindings;
using Oreo.Extensions.Bindings.Generated;

namespace Oreo.Extensions;

/// <summary>
/// The one live <see cref="IBatchReadModelPort"/> implementation (RFC 0002 R25/
/// R26). Each runtime entry owns one immutable instance shared by all contexts
/// of that runtime; it forwards the generated numeric requests to the appended
/// native <c>OreoHostApi.ReadModel</c> callback and returns final typed results.
/// It contains no field ids, family switches or per-model logic.
/// </summary>
internal sealed class HostBatchReadModelPort : IBatchReadModelPort
{
    private readonly ExtensionContext _context;

    internal HostBatchReadModelPort(ExtensionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public void ReadBatch(ReadOnlySpan<ReadSlotRequest> requests, Span<ReadBatchResult> results)
    {
        if (results.Length != requests.Length)
            throw new ArgumentException("Batch result length must equal request length.", nameof(results));
        if (requests.Length == 0) return;
        _context.TryReadModelBatch(requests, results);
    }
}

public sealed unsafe partial class ExtensionContext
{
    /// <summary>
    /// Calls the appended native <c>OreoHostApi.ReadModel</c> callback for one
    /// synchronous generic batch. The guard checks only the ABI prefix/size,
    /// capability bit and callback slot before touching offset 144; an old,
    /// host-less or malformed host fails closed to <see cref="ReadStatus.HostUnavailable"/>
    /// without invoking any legacy <c>Get</c>/<c>IniValue</c> callback.
    /// </summary>
    internal void TryReadModelBatch(ReadOnlySpan<ReadSlotRequest> requests, Span<ReadBatchResult> results)
    {
        if (results.Length != requests.Length)
            throw new ArgumentException("Batch result length must equal request length.", nameof(results));
        if (requests.Length == 0) return;

        OreoHostApi* host = _host;
        // All read-model host fields live in the frozen 0..15-byte prefix
        // (AbiVersion, StructSize, Capabilities) until the callback slot is
        // proven present; a 144-byte host never reaches the ReadModel read.
        if (host == null
            || host->StructSize < (uint)sizeof(OreoHostApi)
            || (host->AbiVersion >> 16) != OreoAbi.AbiMajor
            || (host->Capabilities & OreoHostCapabilities.ReadModelV1) == 0
            || host->ReadModel == null)
        {
            Fill(results, ReadStatus.HostUnavailable);
            return;
        }

        int count = requests.Length;
        if (count > (int)OreoReadModelLimits.MaxRequestsPerCall)
        {
            Fill(results, ReadStatus.InvalidArgument);
            return;
        }

        var rawRequests = new OreoReadModelRequest[count];
        var rawResults = new OreoReadModelResult[count];
        GCHandle[]? argHandles = null;
        try
        {
            for (int index = 0; index < count; index++)
            {
                ReadSlotRequest request = requests[index];
                ReadTarget target = request.Target;
                var raw = new OreoReadModelRequest
                {
                    Subject = target.Subject,
                    TypeNameHash = target.TypeNameHash,
                    HouseId = target.HouseId,
                    SectionNameHash = target.SectionNameHash,
                    CellX = target.CellX,
                    CellY = target.CellY,
                    Family = (uint)request.Family,
                    FieldId = request.FieldId,
                    AuxIndex = request.AuxIndex,
                    Conversion = (uint)request.Conversion,
                    ArgLen = 0,
                    Flags = 0,
                    ArgUtf8 = null,
                };
                if (request.CustomArg is not null)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(request.CustomArg);
                    if (bytes.Length > (int)OreoReadModelLimits.MaxCustomArgBytes)
                    {
                        Fill(results, ReadStatus.InvalidArgument);
                        return;
                    }
                    argHandles ??= new GCHandle[count];
                    argHandles[index] = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                    raw.ArgUtf8 = (byte*)argHandles[index].AddrOfPinnedObject();
                    raw.ArgLen = (uint)bytes.Length;
                }
                rawRequests[index] = raw;
            }

            int status;
            fixed (OreoReadModelRequest* requestPtr = rawRequests)
            fixed (OreoReadModelResult* resultPtr = rawResults)
            {
                status = host->ReadModel(host->Ctx, requestPtr, (uint)count, resultPtr, (uint)count);
            }

            if (status == (int)OreoReadModelCallStatus.Ok)
            {
                for (int index = 0; index < count; index++)
                {
                    OreoReadModelResult raw = rawResults[index];
                    results[index] = ReadBatchResult.FromWire(raw.Status, raw.Kind, raw.Payload);
                }
                return;
            }

            ReadStatus mapped = status switch
            {
                (int)OreoReadModelCallStatus.InvalidArgument => ReadStatus.InvalidArgument,
                (int)OreoReadModelCallStatus.AccessRefused => ReadStatus.AccessRefused,
                _ => ReadStatus.HostUnavailable,
            };
            Fill(results, mapped);
        }
        finally
        {
            if (argHandles is not null)
            {
                for (int index = 0; index < argHandles.Length; index++)
                {
                    if (argHandles[index].IsAllocated) argHandles[index].Free();
                }
            }
        }
    }

    private static void Fill(Span<ReadBatchResult> results, ReadStatus status) =>
        results.Fill(ReadBatchResult.FromStatus(status));
}

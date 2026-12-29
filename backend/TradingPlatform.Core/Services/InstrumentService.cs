using AutoMapper;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Services;

public sealed class InstrumentService : IInstrumentService
{
    private readonly IInstrumentRepository _instrumentRepository;
    private readonly IAdminRequestRepository _adminRequestRepository;
    private readonly IApprovalService _approvalService;
    private readonly IAuditService _auditService;
    private readonly ITransactionManager _transactionManager;
    private readonly ICfdInstrumentSpecificationRepository? _cfdSpecificationRepository;
    private readonly IMapper _mapper;
    private readonly ILogger<InstrumentService> _logger;

    public InstrumentService(
        IInstrumentRepository instrumentRepository,
        IAdminRequestRepository adminRequestRepository,
        IApprovalService approvalService,
        IAuditService auditService,
        ITransactionManager transactionManager,
        IMapper mapper,
        ILogger<InstrumentService> logger,
        ICfdInstrumentSpecificationRepository? cfdSpecificationRepository = null)
    {
        _instrumentRepository = instrumentRepository;
        _adminRequestRepository = adminRequestRepository;
        _approvalService = approvalService;
        _auditService = auditService;
        _transactionManager = transactionManager;
        _cfdSpecificationRepository = cfdSpecificationRepository;
        _mapper = mapper;
        _logger = logger;
    }

    public async Task<InstrumentDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        return await MapInstrumentDtoAsync(instrument, cancellationToken);
    }

    public async Task<InstrumentDto> GetBySymbolAsync(string symbol, CancellationToken cancellationToken = default)
    {
        var instrument = await _instrumentRepository.GetBySymbolAsync(symbol, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with symbol {symbol} not found.");

        return await MapInstrumentDtoAsync(instrument, cancellationToken);
    }

    public async Task<InstrumentDto> GetBySymbolAsync(
        string symbol,
        InstrumentType type,
        CancellationToken cancellationToken = default)
    {
        var instrument = await _instrumentRepository.GetBySymbolAsync(symbol, type, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with symbol {symbol} and type {type} not found.");

        return await MapInstrumentDtoAsync(instrument, cancellationToken);
    }

    public async Task<IEnumerable<InstrumentDto>> GetAllAsync(int page = 1, int pageSize = 50, CancellationToken cancellationToken = default)
    {

        // Get all instruments (could optimize with repository GetPagedAsync if needed)
        var instruments = await _instrumentRepository.GetAllAsync(cancellationToken);
        
        // Apply pagination in memory (for now; could optimize with DB-level pagination)
        var paginated = instruments
            .OrderByDescending(x => x.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize);

        return await Task.WhenAll(paginated.Select(instrument =>
            MapInstrumentDtoAsync(instrument, cancellationToken)));
    }

    public async Task<IEnumerable<InstrumentDto>> GetAllActiveAsync(CancellationToken cancellationToken = default)
    {
        // For public API: only approved and not blocked
        var instruments = await _instrumentRepository.GetAllAsync(cancellationToken);
        var filtered = instruments
            .Where(x => x.Status == InstrumentStatus.Approved && !x.IsBlocked);
        
        return await Task.WhenAll(filtered.Select(instrument =>
            MapInstrumentDtoAsync(instrument, cancellationToken)));
    }

    public async Task<InstrumentDto> RequestCreateAsync(CreateInstrumentRequest request, Guid adminId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Requesting creation for new instrument {Symbol} by admin {AdminId}", request.Symbol, adminId);

        // Validate enum values early
        if (!Enum.TryParse<InstrumentType>(request.Type, true, out var instrumentType))
            throw new ArgumentException($"Invalid instrument type: {request.Type}");

        // The symbol is unique within an instrument type.
        var existing = await _instrumentRepository.GetBySymbolAsync(request.Symbol, instrumentType, cancellationToken);
        if (existing is not null)
            throw new InvalidOperationException($"Instrument with symbol {request.Symbol} and type {instrumentType} already exists.");

        if (!Enum.TryParse<AccountPillar>(request.Pillar, true, out var pillar))
            throw new ArgumentException($"Invalid pillar: {request.Pillar}");

        ValidateCfdSpecification(instrumentType, request.CfdSpecification);

        // Prepare payload
        var payloadJson = JsonSerializer.Serialize(new
        {
            symbol = request.Symbol.ToUpper(),
            name = request.Name,
            description = request.Description ?? string.Empty,
            type = instrumentType.ToString(),
            pillar = pillar.ToString(),
            baseCurrency = request.BaseCurrency.ToUpper(),
            quoteCurrency = request.QuoteCurrency.ToUpper(),
            cfdSpecification = request.CfdSpecification is null
                ? null
                : new
                {
                    contractSize = request.CfdSpecification.ContractSize,
                    minimumLeverage = request.CfdSpecification.MinimumLeverage,
                    maximumLeverage = request.CfdSpecification.MaximumLeverage,
                    isTradingEnabled = request.CfdSpecification.IsTradingEnabled
                }
        });

        // Generate readable reason with creation details
        var creationReason = $"Requested creation: symbol: '{request.Symbol.ToUpper()}', name: '{request.Name}', type: '{instrumentType}', pillar: '{pillar}', baseCurrency: '{request.BaseCurrency.ToUpper()}', quoteCurrency: '{request.QuoteCurrency.ToUpper()}'";

        // Delegate to ApprovalService to create the request
        // This handles idempotency and audit logging
        var approvalRequest = await _approvalService.CreateRequestAsync(
            entityType: "Instrument",
            entityId: null,
            action: AdminRequestActionType.Create,
            requestedByAdminId: adminId,
            reason: creationReason,
            payloadJson: payloadJson,
            cancellationToken: cancellationToken);

        if (approvalRequest.Id == Guid.Empty)
            throw new InvalidOperationException("The instrument creation request returned an empty ID.");

        _logger.LogInformation("Create request created for new instrument {InstrumentId}", approvalRequest.Id);

        return new InstrumentDto(
            Id: approvalRequest.Id,
            Symbol: request.Symbol.ToUpper(),
            Name: request.Name,
            Description: request.Description ?? string.Empty,
            Type: instrumentType.ToString(),
            Pillar: pillar.ToString(),
            BaseCurrency: request.BaseCurrency.ToUpper(),
            QuoteCurrency: request.QuoteCurrency.ToUpper(),
            Status: InstrumentStatus.Draft.ToString(),
            IsBlocked: false,
            CreatedBy: adminId,
            CreatedAtUtc: DateTimeOffset.UtcNow
        );
    }

    // ============ FAZA 3: STATE MACHINE WORKFLOW IMPLEMENTATION ============

    public async Task<InstrumentDto> RequestApprovalAsync(Guid id, Guid adminId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Requesting approval for instrument {InstrumentId} by admin {AdminId}", id, adminId);

        // Fetch and validate instrument
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        // Validate state machine transition: Draft → PendingApproval
        ValidateTransition(instrument.Status, InstrumentStatus.PendingApproval);

        // Validate preconditions
        if (string.IsNullOrWhiteSpace(instrument.Description))
            throw new InvalidOperationException("Instrument description is required before requesting approval.");

        var transactionStarted = false;
        try
        {
            await _transactionManager.BeginTransactionAsync(cancellationToken);
            transactionStarted = true;

            // Delegate to ApprovalService to create the request
            // This handles idempotency and audit logging
            var payloadJson = JsonSerializer.Serialize(new { });

            await _approvalService.CreateRequestAsync(
                entityType: "Instrument",
                entityId: id,
                action: AdminRequestActionType.RequestApproval,
                requestedByAdminId: adminId,
                reason: $"Requested approval by admin {adminId}",
                payloadJson: payloadJson,
                cancellationToken: cancellationToken);

            var updated = instrument with
            {
                Status = InstrumentStatus.PendingApproval,
                ModifiedBy = adminId,
                ModifiedAtUtc = DateTimeOffset.UtcNow
            };

            await _instrumentRepository.UpdateAsync(updated, cancellationToken);
            await _instrumentRepository.SaveChangesAsync(cancellationToken);
            var response = _mapper.Map<InstrumentDto>(updated);
            await _transactionManager.CommitAsync(cancellationToken);
            transactionStarted = false;

            _logger.LogInformation("Approval request created for instrument {InstrumentId}", id);
            return response;
        }
        catch
        {
            if (transactionStarted)
                await _transactionManager.RollbackAsync(cancellationToken);

            await _auditService.LogAdminActionAsync(
                new AdminAuditEvent(
                    adminId,
                    AdminAuditAction.AdminRequestCreated,
                    AuditOutcome.Failed,
                    TargetType: "Instrument",
                    TargetId: id,
                    ErrorCode: "INSTRUMENT_APPROVAL_REQUEST_FAILED"),
                CancellationToken.None);

            throw;
        }
    }

    public async Task<InstrumentDto> RequestUpdateAsync(Guid id, UpdateInstrumentRequest request, Guid adminId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Requesting update for instrument {InstrumentId} by admin {AdminId}", id, adminId);

        // Fetch and validate
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        if (request.CfdSpecification is not null)
            ValidateCfdSpecification(instrument.Type, request.CfdSpecification);

        // Prepare payload
        var payloadJson = JsonSerializer.Serialize(new
        {
            symbol = string.IsNullOrWhiteSpace(request.Symbol) ? null : request.Symbol.ToUpper(),
            name = request.Name,
            description = request.Description,
            baseCurrency = string.IsNullOrWhiteSpace(request.BaseCurrency) ? null : request.BaseCurrency.ToUpper(),
            quoteCurrency = string.IsNullOrWhiteSpace(request.QuoteCurrency) ? null : request.QuoteCurrency.ToUpper(),
            cfdSpecification = request.CfdSpecification is null
                ? null
                : new
                {
                    contractSize = request.CfdSpecification.ContractSize,
                    minimumLeverage = request.CfdSpecification.MinimumLeverage,
                    maximumLeverage = request.CfdSpecification.MaximumLeverage,
                    isTradingEnabled = request.CfdSpecification.IsTradingEnabled
                }
        });

        // Generate readable reason with full payload details
        var updateReason = $"Requested update: name: '{request.Name}', symbol: '{request.Symbol?.ToUpper()}', description: '{request.Description}', baseCurrency: '{request.BaseCurrency}', quoteCurrency: '{request.QuoteCurrency}'";

        // Delegate to ApprovalService to create the request
        // This handles idempotency and audit logging
        await _approvalService.CreateRequestAsync(
            entityType: "Instrument",
            entityId: id,
            action: AdminRequestActionType.Update,
            requestedByAdminId: adminId,
            reason: updateReason,
            payloadJson: payloadJson,
            cancellationToken: cancellationToken);

        _logger.LogInformation("Update request created for instrument {InstrumentId}", id);
        return _mapper.Map<InstrumentDto>(instrument);
    }

    public async Task<InstrumentDto> RequestDeleteAsync(Guid id, Guid adminId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Requesting deletion for instrument {InstrumentId} by admin {AdminId}", id, adminId);

        // Fetch and validate
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        // Prepare payload
        var payloadJson = JsonSerializer.Serialize(new { }); // Delete has no business data

        // Generate readable reason - consistent with block/unblock style
        var deletionReason = $"Requested deletion: symbol: '{instrument.Symbol}', name: '{instrument.Name}'";

        // Delegate to ApprovalService to create the request
        // This handles idempotency and audit logging
        await _approvalService.CreateRequestAsync(
            entityType: "Instrument",
            entityId: id,
            action: AdminRequestActionType.Delete,
            requestedByAdminId: adminId,
            reason: deletionReason,
            payloadJson: payloadJson,
            cancellationToken: cancellationToken);

        _logger.LogInformation("Delete request created for instrument {InstrumentId}", id);
        return _mapper.Map<InstrumentDto>(instrument);
    }

    public async Task<InstrumentDto> RequestBlockAsync(Guid id, string reason, Guid adminId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Requesting block for instrument {InstrumentId} by admin {AdminId}", id, adminId);

        // Fetch and validate
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        // Prepare payload
        var payloadJson = JsonSerializer.Serialize(new { reason = reason });

        // Delegate to ApprovalService to create the request
        // This handles idempotency and audit logging
        await _approvalService.CreateRequestAsync(
            entityType: "Instrument",
            entityId: id,
            action: AdminRequestActionType.Block,
            requestedByAdminId: adminId,
            reason: reason,
            payloadJson: payloadJson,
            cancellationToken: cancellationToken);

        _logger.LogInformation("Block request created for instrument {InstrumentId}", id);
        return _mapper.Map<InstrumentDto>(instrument);
    }

    public async Task<InstrumentDto> RequestUnblockAsync(Guid id, string reason, Guid adminId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Requesting unblock for instrument {InstrumentId} by admin {AdminId}", id, adminId);

        // Fetch and validate
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        // Prepare payload
        var payloadJson = JsonSerializer.Serialize(new { reason = reason });

        // Delegate to ApprovalService to create the request
        // This handles idempotency and audit logging
        await _approvalService.CreateRequestAsync(
            entityType: "Instrument",
            entityId: id,
            action: AdminRequestActionType.Unblock,
            requestedByAdminId: adminId,
            reason: reason,
            payloadJson: payloadJson,
            cancellationToken: cancellationToken);

        _logger.LogInformation("Unblock request created for instrument {InstrumentId}", id);
        return _mapper.Map<InstrumentDto>(instrument);
    }

    public async Task<InstrumentDto> ApproveAsync(Guid id, Guid approverAdminId, CancellationToken cancellationToken = default)
    {
        // 1. Fetch and validate
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        // 2. Validate transition: PendingApproval → Approved
        ValidateTransition(instrument.Status, InstrumentStatus.Approved);

        // 3. Self-approval check (CRITICAL RULE)
        ValidateSelfApproval(approverAdminId, instrument.CreatedBy, "Self-approval is not allowed.");

        // 4. Update status
        var updated = instrument with
        {
            Status = InstrumentStatus.Approved,
            ModifiedBy = approverAdminId,
            ModifiedAtUtc = DateTimeOffset.UtcNow
        };

        await _instrumentRepository.UpdateAsync(updated, cancellationToken);

        // 5. Update/Create AdminRequest for audit trail
        var adminRequest = new AdminRequest(
            Id: Guid.NewGuid(),
            EntityType: "Instrument",
            EntityId: id,
            RequestedByAdminId: approverAdminId,
            ApprovedByAdminId: approverAdminId,
            Action: AdminRequestActionType.Approve,
            Reason: $"Approved by admin {approverAdminId}",
            Status: AdminRequestStatus.Approved,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            ApprovedAtUtc: DateTimeOffset.UtcNow
        );

        await _adminRequestRepository.AddAsync(adminRequest, cancellationToken);
        await _instrumentRepository.SaveChangesAsync(cancellationToken);

        return _mapper.Map<InstrumentDto>(updated);
    }

    public async Task<InstrumentDto> RejectAsync(Guid id, string rejectionReason, Guid rejectedByAdminId, CancellationToken cancellationToken = default)
    {
        // 1. Fetch and validate
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        // 2. Validate transition: PendingApproval → Rejected
        ValidateTransition(instrument.Status, InstrumentStatus.Rejected);

        // 3. Self-approval check (CRITICAL RULE)
        ValidateSelfApproval(rejectedByAdminId, instrument.CreatedBy, "Self-rejection is not allowed.");

        // 4. Validate rejection reason
        if (string.IsNullOrWhiteSpace(rejectionReason) || rejectionReason.Length < 10)
            throw new ArgumentException("Rejection reason must be at least 10 characters.");

        // 5. Update status
        var updated = instrument with
        {
            Status = InstrumentStatus.Rejected,
            ModifiedBy = rejectedByAdminId,
            ModifiedAtUtc = DateTimeOffset.UtcNow
        };

        await _instrumentRepository.UpdateAsync(updated, cancellationToken);

        // 6. Create AdminRequest for audit trail (stores rejection reason)
        var adminRequest = new AdminRequest(
            Id: Guid.NewGuid(),
            EntityType: "Instrument",
            EntityId: id,
            RequestedByAdminId: rejectedByAdminId,
            ApprovedByAdminId: rejectedByAdminId,
            Action: AdminRequestActionType.Reject,
            Reason: rejectionReason, // Store the rejection reason for audit
            Status: AdminRequestStatus.Rejected,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            ApprovedAtUtc: DateTimeOffset.UtcNow
        );

        await _adminRequestRepository.AddAsync(adminRequest, cancellationToken);
        await _instrumentRepository.SaveChangesAsync(cancellationToken);

        return _mapper.Map<InstrumentDto>(updated);
    }

    public async Task<InstrumentDto> RetrySubmissionAsync(Guid id, Guid adminId, CancellationToken cancellationToken = default)
    {
        // 1. Fetch and validate
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        // 2. Validate transition: Rejected → Draft
        ValidateTransition(instrument.Status, InstrumentStatus.Draft);

        // 3. Update status back to Draft
        var updated = instrument with
        {
            Status = InstrumentStatus.Draft,
            ModifiedBy = adminId,
            ModifiedAtUtc = DateTimeOffset.UtcNow
        };

        await _instrumentRepository.UpdateAsync(updated, cancellationToken);

        // 4. Create AdminRequest for audit trail
        var adminRequest = new AdminRequest(
            Id: Guid.NewGuid(),
            EntityType: "Instrument",
            EntityId: id,
            RequestedByAdminId: adminId,
            ApprovedByAdminId: null,
            Action: AdminRequestActionType.RetrySubmission,
            Reason: "Resubmitting after rejection",
            Status: AdminRequestStatus.Pending,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            ApprovedAtUtc: null
        );

        await _adminRequestRepository.AddAsync(adminRequest, cancellationToken);
        await _instrumentRepository.SaveChangesAsync(cancellationToken);

        return _mapper.Map<InstrumentDto>(updated);
    }

    public async Task<InstrumentDto> ArchiveAsync(Guid id, Guid adminId, CancellationToken cancellationToken = default)
    {
        // 1. Fetch and validate
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        // 2. Validate transition: Approved → Archived
        ValidateTransition(instrument.Status, InstrumentStatus.Archived);

        // 3. Update status
        var updated = instrument with
        {
            Status = InstrumentStatus.Archived,
            ModifiedBy = adminId,
            ModifiedAtUtc = DateTimeOffset.UtcNow
        };

        await _instrumentRepository.UpdateAsync(updated, cancellationToken);

        // 4. Create AdminRequest for audit trail
        var adminRequest = new AdminRequest(
            Id: Guid.NewGuid(),
            EntityType: "Instrument",
            EntityId: id,
            RequestedByAdminId: adminId,
            ApprovedByAdminId: adminId,
            Action: AdminRequestActionType.Archive,
            Reason: $"Archived by admin {adminId}",
            Status: AdminRequestStatus.Approved,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            ApprovedAtUtc: DateTimeOffset.UtcNow
        );

        await _adminRequestRepository.AddAsync(adminRequest, cancellationToken);
        await _instrumentRepository.SaveChangesAsync(cancellationToken);

        return _mapper.Map<InstrumentDto>(updated);
    }

    // ============ INTERNAL EXECUTION METHODS (called by ApprovalService after approve) ============

    /// <summary>
    /// Execute approved update operation. Called internally by approval workflow.
    /// </summary>
    public async Task<InstrumentDto> ExecuteApprovedUpdateAsync(Guid id, string payloadJson, CancellationToken cancellationToken = default)
    {
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        try
        {
            var payload = JsonSerializer.Deserialize<JsonElement>(payloadJson);

            string? symbol = null;
            if (payload.TryGetProperty("symbol", out var symbolProperty) && symbolProperty.ValueKind == JsonValueKind.String)
            {
                symbol = symbolProperty.GetString()?.ToUpper();
            }

            if (!string.IsNullOrWhiteSpace(symbol) && !string.Equals(symbol, instrument.Symbol, StringComparison.OrdinalIgnoreCase))
            {
                var existingBySymbol = await _instrumentRepository.GetBySymbolAsync(
                    symbol,
                    instrument.Type,
                    cancellationToken);
                if (existingBySymbol is not null && existingBySymbol.Id != id)
                {
                    throw new InvalidOperationException($"Instrument with symbol {symbol} and type {instrument.Type} already exists.");
                }
            }

            var updated = instrument with
            {
                Symbol = string.IsNullOrWhiteSpace(symbol) ? instrument.Symbol : symbol,
                Name = payload.GetProperty("name").GetString() ?? instrument.Name,
                Description = payload.TryGetProperty("description", out var descProp) && descProp.ValueKind == JsonValueKind.String
                    ? descProp.GetString() ?? instrument.Description
                    : instrument.Description,
                BaseCurrency = payload.TryGetProperty("baseCurrency", out var baseProp) && baseProp.ValueKind == JsonValueKind.String
                    ? baseProp.GetString()?.ToUpper() ?? instrument.BaseCurrency
                    : instrument.BaseCurrency,
                QuoteCurrency = payload.TryGetProperty("quoteCurrency", out var quoteProp) && quoteProp.ValueKind == JsonValueKind.String
                    ? quoteProp.GetString()?.ToUpper() ?? instrument.QuoteCurrency
                    : instrument.QuoteCurrency,
                ModifiedAtUtc = DateTimeOffset.UtcNow
            };

            await _instrumentRepository.UpdateAsync(updated, cancellationToken);
            CfdInstrumentSpecificationDto? cfdDto = null;
            if (instrument.Type == InstrumentType.Cfd &&
                TryReadCfdSpecification(payload, out var cfdSpecification))
            {
                if (_cfdSpecificationRepository is null)
                    throw new InvalidOperationException("CFD specification repository is not configured.");

                var existingSpecification = await _cfdSpecificationRepository
                    .GetByInstrumentIdAsync(id, cancellationToken);
                var specification = new CfdInstrumentSpecification(
                    id,
                    cfdSpecification.ContractSize,
                    cfdSpecification.MinimumLeverage,
                    cfdSpecification.MaximumLeverage,
                    cfdSpecification.IsTradingEnabled);
                if (existingSpecification is null)
                    await _cfdSpecificationRepository.AddAsync(specification, cancellationToken);
                else
                    await _cfdSpecificationRepository.UpdateAsync(specification, cancellationToken);
                cfdDto = new CfdInstrumentSpecificationDto(
                    specification.ContractSize,
                    specification.MinimumLeverage,
                    specification.MaximumLeverage,
                    specification.IsTradingEnabled);
            }
            await _instrumentRepository.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Executed approved update for instrument {InstrumentId}", id);
            var result = _mapper.Map<InstrumentDto>(updated);
            return cfdDto is null ? result : result with { CfdSpecification = cfdDto };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to execute approved update for instrument {InstrumentId}", id);
            throw;
        }
    }

    /// <summary>
    /// Execute approved delete operation. Called internally by approval workflow.
    /// </summary>
    public async Task ExecuteApprovedDeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        await _instrumentRepository.DeleteAsync(id, cancellationToken);
        await _instrumentRepository.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Executed approved delete for instrument {InstrumentId}", id);
    }

    /// <summary>
    /// Execute approved block operation. Called internally by approval workflow.
    /// </summary>
    public async Task<InstrumentDto> ExecuteApprovedBlockAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        var blocked = instrument with
        {
            IsBlocked = true,
            ModifiedAtUtc = DateTimeOffset.UtcNow
        };

        await _instrumentRepository.UpdateAsync(blocked, cancellationToken);
        await _instrumentRepository.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Executed approved block for instrument {InstrumentId}", id);
        return _mapper.Map<InstrumentDto>(blocked);
    }

    /// <summary>
    /// Execute approved unblock operation. Called internally by approval workflow.
    /// </summary>
    public async Task<InstrumentDto> ExecuteApprovedUnblockAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        var unblocked = instrument with
        {
            IsBlocked = false,
            ModifiedAtUtc = DateTimeOffset.UtcNow
        };

        await _instrumentRepository.UpdateAsync(unblocked, cancellationToken);
        await _instrumentRepository.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Executed approved unblock for instrument {InstrumentId}", id);
        return _mapper.Map<InstrumentDto>(unblocked);
    }

    /// <summary>
    /// Execute approved create operation. Called internally by approval workflow.
    /// Deserializes payload JSON and creates new instrument in database.
    /// </summary>
    public async Task<InstrumentDto> ExecuteApprovedCreateAsync(Guid id, string payloadJson, Guid createdByAdminId, CancellationToken cancellationToken = default)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Instrument ID cannot be empty.", nameof(id));

        try
        {
            var payload = JsonSerializer.Deserialize<JsonElement>(payloadJson);
            var symbol = payload.GetProperty("symbol").GetString()?.ToUpper() ?? throw new InvalidOperationException("Symbol not found in payload");
            
            // Parse enums from payload
            var typeStr = payload.GetProperty("type").GetString() ?? throw new InvalidOperationException("Type not found in payload");
            var pillarStr = payload.GetProperty("pillar").GetString() ?? throw new InvalidOperationException("Pillar not found in payload");
            
            if (!Enum.TryParse<InstrumentType>(typeStr, true, out var instrumentType))
                throw new ArgumentException($"Invalid instrument type in payload: {typeStr}");
            
            if (!Enum.TryParse<AccountPillar>(pillarStr, true, out var pillar))
                throw new ArgumentException($"Invalid pillar in payload: {pillarStr}");

            // Check whether this symbol/type pair already exists (double-check safety).
            var existingBySymbol = await _instrumentRepository.GetBySymbolAsync(symbol, instrumentType, cancellationToken);
            if (existingBySymbol is not null)
                throw new InvalidOperationException($"Instrument with symbol {symbol} and type {instrumentType} already exists.");

            // Create new instrument from payload
            var newInstrument = new Instrument(
                Id: id,  // Use the ID from AdminRequest.InstrumentId
                Symbol: symbol,
                Name: payload.GetProperty("name").GetString() ?? "",
                Description: payload.GetProperty("description").GetString() ?? string.Empty,
                Type: instrumentType,
                Pillar: pillar,
                BaseCurrency: payload.GetProperty("baseCurrency").GetString()?.ToUpper() ?? "",
                QuoteCurrency: payload.GetProperty("quoteCurrency").GetString()?.ToUpper() ?? "",
                Status: InstrumentStatus.Approved,
                IsBlocked: false,
                CreatedBy: createdByAdminId,
                CreatedAtUtc: DateTimeOffset.UtcNow,
                ModifiedBy: createdByAdminId,
                ModifiedAtUtc: DateTimeOffset.UtcNow
            );

            await _instrumentRepository.AddAsync(newInstrument, cancellationToken);
            CfdInstrumentSpecificationDto? cfdDto = null;
            if (instrumentType == InstrumentType.Cfd)
            {
                if (!TryReadCfdSpecification(payload, out var cfdSpecification))
                    throw new InvalidOperationException("CFD instruments require trading specification.");
                if (_cfdSpecificationRepository is null)
                    throw new InvalidOperationException("CFD specification repository is not configured.");

                ValidateCfdSpecification(instrumentType, cfdSpecification);
                await _cfdSpecificationRepository.AddAsync(
                    new CfdInstrumentSpecification(
                        id,
                        cfdSpecification.ContractSize,
                        cfdSpecification.MinimumLeverage,
                        cfdSpecification.MaximumLeverage,
                        cfdSpecification.IsTradingEnabled),
                    cancellationToken);
                cfdDto = new CfdInstrumentSpecificationDto(
                    cfdSpecification.ContractSize,
                    cfdSpecification.MinimumLeverage,
                    cfdSpecification.MaximumLeverage,
                    cfdSpecification.IsTradingEnabled);
            }
            await _instrumentRepository.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("Executed approved create for instrument {InstrumentId} with symbol {Symbol}", id, symbol);
            var result = _mapper.Map<InstrumentDto>(newInstrument);
            return cfdDto is null ? result : result with { CfdSpecification = cfdDto };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to execute approved create for instrument {InstrumentId}", id);
            throw;
        }
    }

    /// <summary>
    /// EMERGENCY PATH: Blocks instrument IMMEDIATELY without requiring approval (for compliance/emergency scenarios).
    /// This bypasses the approval workflow - use with caution and appropriate role-based authorization in API layer.
    /// CRITICAL: Only allow SuperAdmin or specially-privileged admins to call this endpoint.
    /// </summary>
    public async Task<InstrumentDto> BlockInstrumentImmediateAsync(Guid id, string reason, Guid adminId, CancellationToken cancellationToken = default)
    {
        // 1. Fetch and validate
        var instrument = await _instrumentRepository.GetByIdAsync(id, cancellationToken);
        if (instrument is null)
            throw new InvalidOperationException($"Instrument with ID {id} not found.");

        if (instrument.IsBlocked)
            throw new InvalidOperationException("Instrument is already blocked");

        // 2. Validate reason
        if (string.IsNullOrWhiteSpace(reason) || reason.Length < 5)
            throw new ArgumentException("Blocking reason must be at least 5 characters");

        // 3. Perform immediate block (NO approval request created)
        var blocked = instrument with
        {
            IsBlocked = true,
            ModifiedAtUtc = DateTimeOffset.UtcNow
        };

        await _instrumentRepository.UpdateAsync(blocked, cancellationToken);

        // 4. Create audit log entry (retroactive - after immediate execution)
        var auditRequest = new AdminRequest(
            Id: Guid.NewGuid(),
            EntityType: "Instrument",
            EntityId: id,
            RequestedByAdminId: adminId,
            ApprovedByAdminId: adminId,  // Self-approved emergency action
            Action: AdminRequestActionType.Block,
            Reason: $"[IMMEDIATE/EMERGENCY] {reason}",
            Status: AdminRequestStatus.Approved,  // Mark as approved since it was executed immediately
            CreatedAtUtc: DateTimeOffset.UtcNow,
            ApprovedAtUtc: DateTimeOffset.UtcNow,
            PayloadJson: JsonSerializer.Serialize(new { reason = reason, isImmediate = true })
        );

        await _adminRequestRepository.AddAsync(auditRequest, cancellationToken);
        await _instrumentRepository.SaveChangesAsync(cancellationToken);

        _logger.LogWarning("EMERGENCY BLOCK executed immediately for instrument {InstrumentId} by admin {AdminId}. Reason: {Reason}", id, adminId, reason);
        return _mapper.Map<InstrumentDto>(blocked);
    }

    // ============ HELPER METHODS: STATE MACHINE VALIDATION ============

    /// <summary>
    /// Validates if a state transition is legal according to state machine rules.
    /// Throws InvalidOperationException if transition is not allowed.
    /// </summary>
    private static void ValidateTransition(InstrumentStatus fromStatus, InstrumentStatus toStatus)
    {
        var isAllowed = (fromStatus, toStatus) switch
        {
            // Explicit allowed transitions
            (InstrumentStatus.Draft, InstrumentStatus.PendingApproval) => true,
            (InstrumentStatus.PendingApproval, InstrumentStatus.Approved) => true,
            (InstrumentStatus.PendingApproval, InstrumentStatus.Rejected) => true,
            (InstrumentStatus.Rejected, InstrumentStatus.Draft) => true,
            (InstrumentStatus.Approved, InstrumentStatus.Blocked) => true,
            (InstrumentStatus.Blocked, InstrumentStatus.Approved) => true,
            (InstrumentStatus.Approved, InstrumentStatus.Archived) => true,

            // All others are forbidden
            _ => false
        };

        if (!isAllowed)
            throw new InvalidOperationException(
                $"Cannot transition instrument status from {fromStatus} to {toStatus}. " +
                $"This transition is not allowed by the state machine rules.");
    }

    /// <summary>
    /// Validates that the approver is not the creator (self-approval prevention).
    /// Throws InvalidOperationException if approverAdminId equals creatorAdminId.
    /// </summary>
    private static void ValidateSelfApproval(Guid approverAdminId, Guid creatorAdminId, string message = "Self-approval is not allowed.")
    {
        if (approverAdminId == creatorAdminId)
            throw new InvalidOperationException(message);
    }

    private static void ValidateCfdSpecification(
        InstrumentType instrumentType,
        CfdInstrumentSpecificationRequest? specification)
    {
        if (instrumentType != InstrumentType.Cfd)
            return;
        if (specification is null)
            throw new ArgumentException("CFD instruments require trading specification.");
        if (specification.ContractSize <= 0)
            throw new ArgumentException("CFD contract size must be greater than zero.");
        if (specification.MinimumLeverage < 1)
            throw new ArgumentException("CFD minimum leverage must be at least 1.");
        if (specification.MaximumLeverage < specification.MinimumLeverage)
            throw new ArgumentException("CFD maximum leverage must not be lower than minimum leverage.");
    }

    private static bool TryReadCfdSpecification(
        JsonElement payload,
        out CfdInstrumentSpecificationRequest specification)
    {
        specification = null!;
        if (!payload.TryGetProperty("cfdSpecification", out var property) ||
            property.ValueKind != JsonValueKind.Object)
            return false;

        if (!property.TryGetProperty("contractSize", out var contractSize) ||
            !property.TryGetProperty("minimumLeverage", out var minimumLeverage) ||
            !property.TryGetProperty("maximumLeverage", out var maximumLeverage))
            return false;

        if (!contractSize.TryGetDecimal(out var contractSizeValue) ||
            !minimumLeverage.TryGetDecimal(out var minimumLeverageValue) ||
            !maximumLeverage.TryGetDecimal(out var maximumLeverageValue))
            return false;

        var enabled = true;
        if (property.TryGetProperty("isTradingEnabled", out var enabledProperty))
        {
            if (enabledProperty.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return false;
            enabled = enabledProperty.GetBoolean();
        }

        specification = new CfdInstrumentSpecificationRequest(
            contractSizeValue,
            minimumLeverageValue,
            maximumLeverageValue,
            enabled);
        return true;
    }

    private async Task<InstrumentDto> MapInstrumentDtoAsync(
        Instrument instrument,
        CancellationToken cancellationToken)
    {
        var dto = _mapper.Map<InstrumentDto>(instrument);
        if (instrument.Type != InstrumentType.Cfd || _cfdSpecificationRepository is null)
            return dto;

        var specification = await _cfdSpecificationRepository
            .GetByInstrumentIdAsync(instrument.Id, cancellationToken);
        return specification is null
            ? dto
            : dto with
            {
                CfdSpecification = new CfdInstrumentSpecificationDto(
                    specification.ContractSize,
                    specification.MinimumLeverage,
                    specification.MaximumLeverage,
                    specification.IsTradingEnabled)
            };
    }

    /// <summary>
    /// Computes SHA256 hash of payload for idempotency comparison.
    /// Handles both JSON strings and objects.
    /// </summary>
    private string ComputePayloadHash(object payload)
    {
        try
        {
            string json = payload is string str ? str : JsonSerializer.Serialize(payload);
            byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(json));
            return Convert.ToBase64String(hashBytes);
        }
        catch
        {
            // Fallback: return empty hash if serialization fails
            return string.Empty;
        }
    }
}

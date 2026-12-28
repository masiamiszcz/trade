using System.Text.Json;
using StackExchange.Redis;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Services;

public sealed class RedisUserRegistrationVerificationStore : IUserRegistrationVerificationStore
{
    private const string RegistrationPrefix = "user:registration:email:";
    private const string ResendCooldownPrefix = "user:registration:email-resend:";
    private const string ResendCountPrefix = "user:registration:email-resend-count:";
    private const int MaxResendsPerWindow = 5;
    private const int ResendWindowSeconds = 3600;

    private const string ConsumeTokenScript = """
        local storedHash = redis.call('HGET', KEYS[1], 'verificationTokenHash')
        if not storedHash or storedHash ~= ARGV[1] then
            return nil
        end

        local registration = redis.call('HGET', KEYS[1], 'registration')
        if not registration then
            return nil
        end

        redis.call('DEL', KEYS[1])
        redis.call('DEL', KEYS[2])
        redis.call('DEL', KEYS[3])
        return registration
        """;

    private const string UpdateTokenHashScript = """
        if redis.call('EXISTS', KEYS[1]) == 0 then
            return 0
        end

        redis.call('HSET', KEYS[1], 'verificationTokenHash', ARGV[1])
        return 1
        """;

    private const string AcquireResendCooldownScript = """
        if redis.call('EXISTS', KEYS[1]) == 0 then
            return 0
        end

        local count = tonumber(redis.call('GET', KEYS[3]) or '0')
        if count >= tonumber(ARGV[2]) then
            return 0
        end

        local acquired = redis.call('SET', KEYS[2], '1', 'EX', ARGV[1], 'NX')
        if not acquired then
            return 0
        end

        local updatedCount = redis.call('INCR', KEYS[3])
        if updatedCount == 1 then
            redis.call('EXPIRE', KEYS[3], ARGV[3])
        end

        return 1
        """;

    private readonly IConnectionMultiplexer _redis;

    public RedisUserRegistrationVerificationStore(IConnectionMultiplexer redis)
    {
        _redis = redis ?? throw new ArgumentNullException(nameof(redis));
    }

    public async Task CreateAsync(
        PendingUserRegistration registration,
        string verificationTokenHash,
        TimeSpan timeToLive,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentException.ThrowIfNullOrWhiteSpace(verificationTokenHash);
        if (timeToLive <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeToLive));

        cancellationToken.ThrowIfCancellationRequested();
        var db = _redis.GetDatabase();
        var key = RegistrationKey(registration.RegistrationId);
        var values = new HashEntry[]
        {
            new("registration", JsonSerializer.Serialize(registration)),
            new("verificationTokenHash", verificationTokenHash)
        };

        await db.HashSetAsync(key, values);
        if (!await db.KeyExpireAsync(key, timeToLive))
        {
            await db.KeyDeleteAsync(key);
            throw new InvalidOperationException("The pending registration could not be assigned an expiration.");
        }
    }

    public async Task<PendingUserRegistration?> GetAsync(
        Guid registrationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await _redis.GetDatabase().HashGetAsync(
            RegistrationKey(registrationId),
            "registration");
        return value.IsNull
            ? null
            : JsonSerializer.Deserialize<PendingUserRegistration>((string)value!);
    }

    public async Task<PendingUserRegistration?> ConsumeVerificationTokenAsync(
        Guid registrationId,
        string verificationTokenHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(verificationTokenHash);
        cancellationToken.ThrowIfCancellationRequested();

        var result = await _redis.GetDatabase().ScriptEvaluateAsync(
            ConsumeTokenScript,
            new RedisKey[]
            {
                RegistrationKey(registrationId),
                ResendCooldownKey(registrationId),
                ResendCountKey(registrationId)
            },
            new RedisValue[] { verificationTokenHash });

        return result.IsNull
            ? null
            : JsonSerializer.Deserialize<PendingUserRegistration>((string)result!);
    }

    public async Task<bool> UpdateVerificationTokenHashAsync(
        Guid registrationId,
        string verificationTokenHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(verificationTokenHash);
        cancellationToken.ThrowIfCancellationRequested();

        var result = await _redis.GetDatabase().ScriptEvaluateAsync(
            UpdateTokenHashScript,
            new RedisKey[] { RegistrationKey(registrationId) },
            new RedisValue[] { verificationTokenHash });
        return (int)result == 1;
    }

    public async Task<bool> TryAcquireResendCooldownAsync(
        Guid registrationId,
        TimeSpan cooldown,
        CancellationToken cancellationToken = default)
    {
        if (cooldown <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(cooldown));
        cancellationToken.ThrowIfCancellationRequested();

        var result = await _redis.GetDatabase().ScriptEvaluateAsync(
            AcquireResendCooldownScript,
            new RedisKey[]
            {
                RegistrationKey(registrationId),
                ResendCooldownKey(registrationId),
                ResendCountKey(registrationId)
            },
            new RedisValue[]
            {
                (int)Math.Ceiling(cooldown.TotalSeconds),
                MaxResendsPerWindow,
                ResendWindowSeconds
            });
        return (int)result == 1;
    }

    public async Task DeleteAsync(
        Guid registrationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _redis.GetDatabase().KeyDeleteAsync(new RedisKey[]
        {
            RegistrationKey(registrationId),
            ResendCooldownKey(registrationId),
            ResendCountKey(registrationId)
        });
    }

    private static RedisKey RegistrationKey(Guid registrationId) =>
        $"{RegistrationPrefix}{registrationId:N}";

    private static RedisKey ResendCooldownKey(Guid registrationId) =>
        $"{ResendCooldownPrefix}{registrationId:N}";

    private static RedisKey ResendCountKey(Guid registrationId) =>
        $"{ResendCountPrefix}{registrationId:N}";
}

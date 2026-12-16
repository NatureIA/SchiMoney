using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.RateLimiting;

namespace Atlas.Services;

// Instance-local, bounded, non-queuing controls. No database queries, background jobs,
// subscription quotas or changes to financial operations. The existing trusted proxy
// configuration is respected; never consume a client-supplied X-Forwarded-For directly.
public static class AvailabilityGuards {
    private const string DisabledKey="AvailabilityGuards:Enabled";
    private const int AnonymousBuckets=1024;
    internal static bool Enabled(IConfiguration config)=>config.GetValue(DisabledKey,true);

    public static IServiceCollection AddAtlasAvailabilityGuards(this IServiceCollection services,IConfiguration config){
        services.AddSingleton<LoginAttemptGuard>();
        services.AddRateLimiter(options=>{
            options.RejectionStatusCode=StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter=Enabled(config)?CreateLimiter():null;
            options.OnRejected=async(context,ct)=>await RejectAsync(context.HttpContext,context.Lease,ct);
        });
        return services;
    }

    private static ControllerActionDescriptor? Action(HttpContext context)=>
        context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
    private static bool IsAction(HttpContext context,string controller,params string[] actions){
        var descriptor=Action(context);
        return descriptor is not null&&string.Equals(descriptor.ControllerName,controller,StringComparison.OrdinalIgnoreCase)
            &&actions.Any(action=>string.Equals(descriptor.ActionName,action,StringComparison.OrdinalIgnoreCase));
    }
    private static string Path(HttpContext context)=>context.Request.Path.Value?.TrimEnd('/').ToLowerInvariant()??"";
    private static bool Authenticated(HttpContext context)=>context.User.Identity?.IsAuthenticated==true
        &&!string.IsNullOrWhiteSpace(context.User.FindFirstValue(ClaimTypes.NameIdentifier));
    private static string UserKey(HttpContext context)=>context.User.FindFirstValue(ClaimTypes.NameIdentifier)??"unknown";
    // A fixed number of anonymous partitions prevents attacker-controlled key cardinality
    // from exhausting RAM. Hash collisions can briefly share capacity, not permissions.
    internal static string Bucket(string key,int count)=>((uint)StringComparer.Ordinal.GetHashCode(key)%(uint)count).ToString(CultureInfo.InvariantCulture);
    private static string Origin(HttpContext context){
        var ip=context.Connection.RemoteIpAddress;
        if(ip is null)return "unknown";
        if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
        // Aggregate IPv6 privacy addresses by /64, avoiding trivial partition churn.
        if(ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetworkV6){
            var bytes=ip.GetAddressBytes();Array.Clear(bytes,8,8);ip=new IPAddress(bytes);
        }
        return Bucket(ip.ToString(),AnonymousBuckets);
    }
    private static bool Probe(HttpContext context)=>Path(context) is "/health" or "/health/http-post";
    private static bool Dispatch(HttpContext context)=>IsAction(context,"Push","Dispatch")||Path(context)=="/api/push/dispatch";
    private static bool Receipt(HttpContext context)=>IsAction(context,"Push","Receipt")||Path(context)=="/api/push/receipt";
    private static bool Login(HttpContext context)=>HttpMethods.IsPost(context.Request.Method)&&
        (IsAction(context,"Account","Login")||Path(context) is "/conta/entrar");
    private static string Lane(HttpContext context)=>Probe(context)?"probe":Dispatch(context)?"dispatch":
        Receipt(context)?"receipt":Login(context)?"login":Authenticated(context)?"user":"public";
    private static bool Query(HttpContext context)=>Lane(context)=="user"&&(
        IsAction(context,"Home","Index","CategoryExpenses")||
        IsAction(context,"Revenue","Index")||IsAction(context,"Expenses","Index")||
        IsAction(context,"Reports","Index")||IsAction(context,"Notifications","Index")||
        IsAction(context,"Intelligence","Ask","PrepareExpense")||
        IsAction(context,"ChatManagement","Search","Preview"));

    private static RateLimitPartition<string> Concurrent(string key,int limit)=>
        RateLimitPartition.GetConcurrencyLimiter(key,_=>new ConcurrencyLimiterOptions{
            PermitLimit=limit,QueueLimit=0,QueueProcessingOrder=QueueProcessingOrder.OldestFirst
        });
    internal static RateLimitPartition<string> Burst(string key,int capacity,int refill,int seconds)=>
        RateLimitPartition.GetTokenBucketLimiter(key,_=>new TokenBucketRateLimiterOptions{
            TokenLimit=capacity,TokensPerPeriod=refill,ReplenishmentPeriod=TimeSpan.FromSeconds(seconds),
            AutoReplenishment=true,QueueLimit=0,QueueProcessingOrder=QueueProcessingOrder.OldestFirst
        });
    private static RateLimitPartition<string> None()=>RateLimitPartition.GetNoLimiter("none");

    public static PartitionedRateLimiter<HttpContext> CreateLimiter()=>PartitionedRateLimiter.CreateChained(
        // Separate capacity for normal use, anonymous requests, login hashing, probes and
        // signed background notifications. A saturated public lane does not consume user permits.
        PartitionedRateLimiter.Create<HttpContext,string>(context=>{
            var lane=Lane(context);
            return Concurrent(lane,lane switch{
                "user"=>32,"login"=>4,"public"=>8,"receipt"=>4,"dispatch"=>1,_=>4
            });
        }),
        PartitionedRateLimiter.Create<HttpContext,string>(context=>Query(context)?Concurrent("financial-read",12):None()),
        PartitionedRateLimiter.Create<HttpContext,string>(context=>Lane(context) switch{
            "user"=>Concurrent("user:"+UserKey(context),12),
            "public"=>Concurrent("public:"+Origin(context),6),
            _=>None()
        }),
        PartitionedRateLimiter.Create<HttpContext,string>(context=>Query(context)?
            Concurrent("query:"+UserKey(context),4):None()),
        PartitionedRateLimiter.Create<HttpContext,string>(context=>Lane(context) switch{
            "user"=>Burst("user:"+UserKey(context),180,30,10),
            "login"=>Burst("login:"+Origin(context),24,6,10),
            "public"=>Burst("public:"+Origin(context),90,30,10),
            "receipt"=>Burst("receipt:"+Origin(context),120,30,10),
            "probe"=>Burst("probe:"+Origin(context),120,30,10),
            _=>None()
        }),
        PartitionedRateLimiter.Create<HttpContext,string>(context=>Query(context)?
            Burst("query:"+UserKey(context),36,8,10):None())
    );

    internal static int RetrySeconds(RateLimitLease lease)=>lease.TryGetMetadata(MetadataName.RetryAfter,out var retry)?
        Math.Max(1,(int)Math.Ceiling(retry.TotalSeconds)):2;

    public static async Task RejectAsync(HttpContext context,RateLimitLease lease,CancellationToken ct){
        var response=context.Response;
        response.StatusCode=StatusCodes.Status429TooManyRequests;
        response.Headers["Retry-After"]=RetrySeconds(lease).ToString(CultureInfo.InvariantCulture);
        response.Headers.CacheControl="no-store";
        const string message="Muitas solicitações em pouco tempo. Aguarde alguns instantes e tente novamente.";
        var request=context.Request;
        if((request.ContentType?.StartsWith("application/json",StringComparison.OrdinalIgnoreCase)??false)||
           request.Headers.Accept.ToString().Contains("application/json",StringComparison.OrdinalIgnoreCase)||
           Path(context).StartsWith("/api/",StringComparison.Ordinal)||
           IsAction(context,"Intelligence","Ask","PrepareExpense","ConfirmExpense")||
           IsAction(context,"ChatManagement","Search","Preview","Confirm")){
            await response.WriteAsJsonAsync(new{error=message},cancellationToken:ct);
        }else{
            response.ContentType="text/plain; charset=utf-8";
            await response.WriteAsync(message,ct);
        }
    }
}

// Account throttling complements IP limits against distributed password guessing.
// It never deactivates an account; capacity refills automatically. Fixed buckets
// prevent arbitrary email addresses from creating unbounded memory entries.
public sealed class LoginAttemptGuard(IConfiguration config):IDisposable {
    private readonly PartitionedRateLimiter<string> attempts=PartitionedRateLimiter.Create<string,string>(
        email=>AvailabilityGuards.Burst(AvailabilityGuards.Bucket(email,4096),12,3,15));
    public bool TryEnter(string normalizedEmail,out int retryAfter){
        retryAfter=0;
        if(!AvailabilityGuards.Enabled(config))return true;
        using var lease=attempts.AttemptAcquire(normalizedEmail);
        if(lease.IsAcquired)return true;
        retryAfter=AvailabilityGuards.RetrySeconds(lease);
        return false;
    }
    public void Dispose()=>attempts.Dispose();
}

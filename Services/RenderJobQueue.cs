using System.Threading.Channels;
using BlenderRenderController.Models;

namespace BlenderRenderController.Services;

public interface IRenderJobQueue
{
    ValueTask QueueAsync(RenderJob job, CancellationToken cancellationToken);
    ValueTask<RenderJob> DequeueAsync(CancellationToken cancellationToken);
}

public sealed class RenderJobQueue : IRenderJobQueue
{
    private readonly Channel<RenderJob> _channel =
        Channel.CreateBounded<RenderJob>(new BoundedChannelOptions(20)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

    public ValueTask QueueAsync(RenderJob job, CancellationToken cancellationToken)
        => _channel.Writer.WriteAsync(job, cancellationToken);

    public ValueTask<RenderJob> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);
}

namespace Bmp.Application.Abstractions.Messaging;

/// <summary>
/// A use case. Every command and query handler implements this, so the pipeline (state gate, module gate,
/// authorization, transaction; Architecture §5.2) can decorate all of them the same way. Hosts resolve
/// <c>IHandler&lt;TRequest, TResult&gt;</c> from DI and never construct handlers directly.
/// </summary>
public interface IHandler<in TRequest, TResult>
{
    Task<TResult> HandleAsync(TRequest request, CancellationToken cancellationToken = default);
}
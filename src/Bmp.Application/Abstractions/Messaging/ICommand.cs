namespace Bmp.Application.Abstractions.Messaging;

/// <summary>A use case that changes state (Architecture AR-15). Must not carry <c>ActivityId</c> (AR-16).</summary>
#pragma warning disable CA1040 // Marker interface: the pipeline dispatches on it.
public interface ICommand<TResult>;

/// <summary>A read-only use case (Architecture AR-15). Must not carry <c>ActivityId</c> (AR-16).</summary>
public interface IQuery<TResult>;
#pragma warning restore CA1040

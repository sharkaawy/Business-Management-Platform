using Bmp.Domain.Common;

namespace Bmp.Domain.Tests.Common;

/// <summary>AR-18, AR-19.</summary>
public sealed class ResultTests
{
    private static readonly Error StockError = Error.BusinessRule("STK-10", "Errors.Stock.Insufficient");

    [Fact]
    public void Success_has_no_error()
    {
        var result = Result.Success();

        result.IsSuccess.ShouldBeTrue();
        result.Error.ShouldBeNull();
    }

    [Fact]
    public void Error_converts_to_failure_with_rule_code()
    {
        Result result = StockError;

        result.IsFailure.ShouldBeTrue();
        result.Error!.Code.ShouldBe("STK-10");
        result.Error.Type.ShouldBe(ErrorType.BusinessRule);
    }

    [Fact]
    public void Value_result_round_trips()
    {
        Result<int> ok = 42;
        Result<int> failed = StockError;

        ok.Value.ShouldBe(42);
        failed.IsFailure.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => failed.Value);
    }

    [Fact]
    public void Concurrency_error_has_fixed_code()
    {
        Error.Concurrency().Code.ShouldBe("CONCURRENCY");
        Error.Concurrency().Type.ShouldBe(ErrorType.Concurrency);
    }
}

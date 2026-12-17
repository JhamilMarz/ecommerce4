namespace Platform.SharedKernel.Results;

/// <summary>Lets generic code (e.g. pipeline behaviors) create a failed result of <typeparamref name="TSelf"/> without reflection.</summary>
public interface IFailureFactory<TSelf>
    where TSelf : IFailureFactory<TSelf>
{
    static abstract TSelf Failure(Error failure);
}

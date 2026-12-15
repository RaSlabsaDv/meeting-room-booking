namespace MeetingRooms.IntegrationTests;

public static class Concurrently
{
    // All operations wait on one gate, so they reach the API together.
    public static async Task<T[]> RunAsync<T>(IEnumerable<Func<Task<T>>> operations)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = operations
            .Select(async operation =>
            {
                await gate.Task;
                return await operation();
            })
            .ToArray();

        gate.SetResult();
        return await Task.WhenAll(tasks);
    }
}

using Application.Interfaces;
using Hangfire;
using System.Linq.Expressions;

namespace OnlineShop.Infrastructure.Services
{
    public class HangfireBackgroundJobService(IBackgroundJobClient? client = null) : IBackgroundJobService
    {
        public string Schedule<T>(Expression<Func<T, Task>> methodCall, TimeSpan delay)
        {
            if (client is null)
                throw new InvalidOperationException("Background jobs require a configured PostgreSQL connection.");

            return client.Schedule(methodCall, delay);
        }

        public string Enqueue<T>(Expression<Func<T, Task>> methodCall)
        {
            if (client is null)
                throw new InvalidOperationException("Background jobs require a configured PostgreSQL connection.");

            return client.Enqueue(methodCall);
        }
    }
}

using NATS.Client.Core;
using FluentAssertions;

namespace SEOC.Tests.Assertions
{
    public static class NatsAssert
    {
        public static async Task ReceiveMessageAsync<T>(NatsConnection nats, string subject, T expectedMessage, TimeSpan timeout)
        {
            var cts = new CancellationTokenSource(timeout);
            var received = false;
            
            await foreach (var msg in nats.SubscribeAsync<T>(subject).WithCancellation(cts.Token))
            {
                msg.Data.Should().BeEquivalentTo(expectedMessage);
                received = true;
                break;
            }
            
            received.Should().BeTrue($"Expected to receive message on {subject} within {timeout.TotalSeconds} seconds");
        }

        public static async Task ReceiveAnyMessageAsync<T>(NatsConnection nats, string subject, TimeSpan timeout)
        {
            var cts = new CancellationTokenSource(timeout);
            var received = false;
            
            await foreach (var msg in nats.SubscribeAsync<T>(subject).WithCancellation(cts.Token))
            {
                received = true;
                break;
            }
            
            received.Should().BeTrue($"Expected to receive at least one message on {subject} within {timeout.TotalSeconds} seconds");
        }
    }
}

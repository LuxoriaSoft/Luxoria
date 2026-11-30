using LuxAPI.Models.Messaging;
using LuxAPI.Services;
using LuxAPI.Services.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace LuxApi.Tests;

public class EmailQueueTests
{
    private static EmailQueue Create(Mock<IMessagePublisher> publisher, bool fallbackInline = false)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["URI:FrontEnd"] = "http://front" })
            .Build();
        var direct = new EmailService(config, Mock.Of<ILogger<EmailService>>());
        var opt = Options.Create(new RabbitMqOptions { FallbackInline = fallbackInline });
        return new EmailQueue(publisher.Object, direct, opt, Mock.Of<ILogger<EmailQueue>>());
    }

    [Fact]
    public async Task ResetPassword_PublishesEmailMessage()
    {
        var publisher = new Mock<IMessagePublisher>();
        var queue = Create(publisher);

        await queue.SendResetPasswordEmailAsync("a@b.c", "http://reset");

        publisher.Verify(p => p.PublishAsync(
            Topology.EmailKey,
            It.Is<EmailMessage>(m => m.Kind == EmailKind.ResetPassword && m.To == "a@b.c" && m.Args[0] == "http://reset"),
            0,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PublishFailure_WithoutFallback_Throws()
    {
        var publisher = new Mock<IMessagePublisher>();
        publisher.Setup(p => p.PublishAsync(It.IsAny<string>(), It.IsAny<EmailMessage>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broker down"));
        var queue = Create(publisher, fallbackInline: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.SendMentionEmailAsync("a@b.c", "x@y.z", "hi"));
    }
}

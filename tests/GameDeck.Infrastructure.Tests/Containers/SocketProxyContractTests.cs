namespace GameDeck.Infrastructure.Tests.Containers;

/// <summary>
/// The Docker adapter keeps its contract through the socket proxy, with the allow-list the
/// host runs it with: the panel asks Docker for nothing the proxy refuses.
/// </summary>
public sealed class SocketProxyContractTests(SocketProxy proxy) : DockerContainerRuntimeContract(proxy.Endpoint), IClassFixture<SocketProxy>;

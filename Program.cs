using System.ClientModel;
using System.ClientModel.Primitives;
using System.ComponentModel;
using System.Diagnostics;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;

// The gateway's OpenAI-compatible base URL, for example
// https://<host name>/default/models/openai/v1
var endpoint = Environment.GetEnvironmentVariable("AIGW_ENDPOINT")
    ?? throw new InvalidOperationException("Set AIGW_ENDPOINT");
// The alias name. The app never knows which backend model answers.
var alias = Environment.GetEnvironmentVariable("AIGW_MODEL") ?? "chat";
var options = new OpenAIClientOptions { Endpoint = new Uri(endpoint) };
// The OpenAI SDK retries 429s itself (3 times, honouring Retry-After).
// Set AIGW_NO_RETRY=1 to switch that off and see what the gateway really returns.
if (Environment.GetEnvironmentVariable("AIGW_NO_RETRY") == "1")
    options.RetryPolicy = new ClientRetryPolicy(maxRetries: 0);

// Entra ID by default; a runtime API key only if AIGW_API_KEY is set
var apiKey = Environment.GetEnvironmentVariable("AIGW_API_KEY");
ChatClient chat = string.IsNullOrEmpty(apiKey)
    ? new ChatClient(alias,
        new BearerTokenPolicy(new DefaultAzureCredential(), "https://ai.gateway.azure.com/.default"),
        options)
    : new ChatClient(alias, new ApiKeyCredential(apiKey), options);

var mode = args.FirstOrDefault() ?? "call";

if (mode == "call")
{
    // 1. A plain chat completion through the gateway
    ClientResult<ChatCompletion> result = await chat.CompleteChatAsync(
        "In one sentence, what is a model alias in an AI gateway?");
    var headers = result.GetRawResponse().Headers;
    headers.TryGetValue("x-ms-served-model", out var served);
    Console.WriteLine($"Alias sent   : {alias}");
    Console.WriteLine($"Served model : {served}");
    Console.WriteLine($"Body model   : {result.Value.Model}");
    Console.WriteLine($"Tokens       : {result.Value.Usage.InputTokenCount} in / {result.Value.Usage.OutputTokenCount} out");
    Console.WriteLine($"Answer       : {result.Value.Content[0].Text}");
}
else if (mode == "agent")
{
    // 2. The same CostHelper agent from the hosted agents series, now through the gateway
    AIAgent agent = chat.AsIChatClient().AsAIAgent(
        name: "CostHelper",
        instructions: "You help developers estimate the compute cost of Microsoft Foundry hosted agents. " +
                      "Always use the EstimateHostedAgentCost tool for numbers. Keep answers short.",
        tools: [AIFunctionFactory.Create(EstimateHostedAgentCost)]);

    var response = await agent.RunAsync(
        "What does a 0.5 vCPU / 1 GiB hosted agent cost for 40 hours in East US 2?");
    Console.WriteLine(response.Text);
}
else if (mode == "burst")
{
    // 3. Many quick calls, to see which backend answers each one
    int count = args.Length > 1 ? int.Parse(args[1]) : 10;
    for (int i = 1; i <= count; i++)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            ClientResult<ChatCompletion> r = await chat.CompleteChatAsync(
                [new UserChatMessage("Say hi in three words.")],
                new ChatCompletionOptions { MaxOutputTokenCount = 300 });
            r.GetRawResponse().Headers.TryGetValue("x-ms-served-model", out var s);
            Console.WriteLine($"{i,2}: 200  {s,-24} {sw.ElapsedMilliseconds,5} ms");
        }
        catch (ClientResultException ex)
        {
            string? ra = null;
            ex.GetRawResponse()?.Headers.TryGetValue("Retry-After", out ra);
            Console.WriteLine($"{i,2}: {ex.Status}  {"(no answer)",-24} {sw.ElapsedMilliseconds,5} ms  Retry-After: {ra}");
        }
    }
}

[Description("Estimates the compute cost in USD of a Foundry hosted agent for a region, size and number of hours.")]
static string EstimateHostedAgentCost(
    [Description("Azure region, for example 'East US 2' or 'South India'.")] string region,
    [Description("vCPU allocated to the agent, for example 0.5.")] double vcpu,
    [Description("Memory in GiB allocated to the agent, for example 1.")] double memoryGiB,
    [Description("Total hours the agent session is active.")] double hours)
{
    Console.WriteLine($"  [tool] EstimateHostedAgentCost({region}, {vcpu}, {memoryGiB}, {hours})");
    (double cpu, double mem) = region.Trim().ToLowerInvariant() switch
    {
        "east us 2" or "eastus2" => (0.0994, 0.0118),
        "south india" or "southindia" => (0.1094, 0.0130),
        _ => (0, 0)
    };
    if (cpu == 0) return $"No price data for {region}.";
    double total = (vcpu * cpu + memoryGiB * mem) * hours;
    return $"{region}: {hours} hours at {vcpu} vCPU / {memoryGiB} GiB costs about ${total:F2} (vCPU ${cpu}/hr, memory ${mem}/GiB-hr).";
}

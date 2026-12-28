# ADR-002: Python Strands Agents SDK & Amazon Bedrock AgentCore

**Status:** Accepted (Revised 2026-12-28)  
**Owners:** AI Systems Architect / Enterprise Security Engineer  

---

## Context
ORBIT requires six specialized AI agents (Document Intelligence, Evidence Verification, Compliance Investigation, Policy Analysis, Investigation Coordinator, Recommendation) powered by Amazon Bedrock. Earlier drafts proposed custom Python DAG plumbing inside AWS Lambda. We require standardized Model Context Protocol (MCP) tool integration, microVM session isolation, deterministic tool-access policies, managed workload identity, and production-grade OpenTelemetry observability.

## Decision
Implement the **Agent Service** in **Python 3.12+** using the **AWS Strands Agents SDK**, hosted on **Amazon Bedrock AgentCore Runtime** in `ap-south-1`, integrated with:
1. **AgentCore Gateway + Model Context Protocol (MCP)**: Standardized tool discovery and controlled routing to `.NET` service adapters.
2. **AgentCore Identity + AWS IAM**: Managed non-human workload identity for agents without static secrets.
3. **AgentCore Policy (Cedar)**: Deterministic policy enforcement at the Gateway before any MCP tool executes, scoped by agent role and `case_id`.
4. **AgentCore Observability**: Native OpenTelemetry tracing and `/AWS/Bedrock-AgentCore` CloudWatch metrics linked to `Investigation Service` runs.

## Alternatives Considered
1. **Custom Python Orchestrator in AWS Lambda (no AgentCore)**:
   - *Superseded*: Would force us to build and maintain custom MCP gateway auth, microVM isolation, Cedar tool policy enforcement, and OTel plumbing ourselves.
2. **CrewAI / AutoGen Autonomous Multi-Agent Mesh**:
   - *Rejected*: Encourages unbounded agent-to-agent chatter and lacks deterministic Cedar tool governance.
3. **Running AI Agents Inside .NET Services**:
   - *Rejected*: Python + AWS Strands SDK is the primary, first-class ecosystem for Bedrock AgentCore and MCP tooling.

## Consequences
- **Positive**: Strong isolation between probabilistic AI reasoning (Python/AgentCore microVMs) and authoritative business rules (`.NET 10` services), deterministic Cedar tool boundaries, and managed OTel telemetry.
- **Negative**: Requires verifying Bedrock model access (Amazon Nova / Anthropic Claude inference profiles) and AgentCore service quotas in `ap-south-1` prior to Stage 8 deployment.

# Bayesian Utility Model for Production Competition

## Purpose

This document specifies an executable utility model for production selection in the ACT-R Harness Wason-selection demo.
The model assigns utility to each atomic module operation, combines those utilities at the production level, and selects
the production with the greatest expected value.

The central design principle is that utility must measure more than immediate information acquisition. The system must
distinguish between:

- observing a fact;
- interpreting its semantic relevance;
- retaining it after a buffer changes;
- retrieving it later;
- binding an asynchronous result to the request that caused it;
- turning evidence into an explicit task judgment.

An operation is useful when it reduces uncertainty about the final answer *and* leaves that reduction cognitively
available when the answer must be produced.

The resulting model is Bayesian, differentiable, and small enough for a demonstration. It does not require training a
new neural memory model. Gaussian belief updates are analytic, most internal operations are deterministic state
transitions, and Monte Carlo sampling is only needed for uncertain future observations and retrieval outcomes.

## Task and Runtime Context

The demo is a Wason selection task over a 10 x 10 grid of cards. Each card has natural-language content on a front and
back face. Given semantic conditions `P` and `Q`, the rule is:

$$
P(\text{front}) \Longrightarrow \neg Q(\text{back}).
$$

A card violates the rule when its front satisfies `P` and its back satisfies `Q`. The system must identify every
violating card.

The relevant modules are:

- **Visual:** exposes an optional 3 x 3 focus region, the visible text on each card, and the displayed side. It supports
  `flip_cards` within the focus region and `switch_focus`. Results appear in a later cognitive round.
- **Task setup:** exposes invariant task data such as the rule and optional card-distribution information. It has no
  operations.
- **Intention:** stores a stack of goal chunks and exposes the top chunk as `current_goal`. It supports `modify_goal`,
  `push_subgoal`, and `pop_goal`.
- **Declarative memory:** exposes an optional retrieved chunk. It supports asynchronous `retrieve_chunk` and
  `create_chunk` operations.

Procedural rules generate candidate strategies. The utility model does not replace those rules; it acts as the
subsymbolic estimator that decides which matched strategy is currently most valuable.

Representative general-purpose productions are:

- `free-exploration`: request information from stale or incomplete buffers and record why it was requested.
- `decompose-goal`: isolate a bounded subtask, update the parent goal, and push the subgoal.
- `consolidate-memory`: store a completed outcome, pop the completed goal, and merge the result into its parent.
- `interpret-information`: turn unprocessed buffer content into a conclusion recorded in the current goal.

Representative task-specific productions are:

- `mandatory-flip-check`: reveal the hidden side of cards whose unseen face matters to the rule.
- `rule-grounded-judgment`: record an explicit violation verdict from known card evidence.
- `coverage-assurance`: direct attention toward cards or regions that remain insufficiently inspected.

## Design Requirements

The utility model must satisfy the following requirements:

1. Assign a dynamic utility to every atomic module operation.
2. Evaluate the actual joint effect of all operations in a production.
3. Preserve an additive per-operation explanation of production utility without double-counting interactions.
4. Value task-relevant uncertainty reduction rather than generic information gain.
5. Represent perception, interpretation, memory, retrieval, goal retention, and asynchronous binding separately.
6. Support stochastic observations and deterministic cognitive transformations in one transition model.
7. Remain differentiable so parameters can later be learned by gradient-based methods.
8. Stay simple enough to implement without training an auxiliary neural network.

## 1. World Beliefs and Task Variables

### 1.1 Semantic beliefs

For each card $i$, introduce two latent semantic variables:

$$
Z_i^P, \qquad Z_i^Q.
$$

Their logistic transforms represent the degree or probability that the card faces satisfy the rule conditions:

$$
p_i = \sigma(Z_i^P), \qquad q_i = \sigma(Z_i^Q),
$$

where $p_i$ concerns the front face and $q_i$ concerns the back face.

The violation variable is:

$$
V_i = P_i \land Q_i.
$$

Conditioned on $p_i$ and $q_i$:

$$
\Pr(V_i = 1 \mid p_i, q_i) = p_i q_i.
$$

With the practical factorized posterior approximation

$$
q(Z_i^P, Z_i^Q) \approx q(Z_i^P)q(Z_i^Q),
$$

the current violation probability is:

$$
v_i = \Pr(V_i = 1 \mid \mathcal I_t)
\approx \mathbb E[p_i]\mathbb E[q_i].
$$

The system's task is to drive every $v_i$ close to either 0 or 1, not merely to learn arbitrary details about every
card face.

### 1.2 Why violation entropy is the objective

The utility target should be the vector of final judgments:

$$
X = (V_1, \ldots, V_{100}),
$$

not the complete vector of semantic face variables. Under an independent-card approximation, task entropy is:

$$
H_{\text{task}} \approx \sum_{i=1}^{100} h(v_i),
$$

where binary entropy is:

$$
h(v) = -v\log v - (1-v)\log(1-v).
$$

This choice produces the correct Wason behavior. If $p_i \approx 1$, uncertainty about $q_i$ is highly relevant. If
$p_i \approx 0$, learning the back face contributes little to identifying a violation. The symmetric argument applies
when the back is visible first.

Generic entropy over $(P_i,Q_i)$ would overvalue facts that are uncertain but irrelevant to the final verdict.

## 2. Semantic Observation Model

### 2.1 Recommended logit-Gaussian representation

Use a Gaussian belief over each semantic logit:

$$
Z_i^P \sim \mathcal N(\mu_{iP}, s_{iP}^2),
$$

and equivalently for $Z_i^Q$. A semantic interpreter, embedding model, or LLM produces a soft score $o \in (0,1)$.
Transform it to logit space:

$$
y = \operatorname{logit}(o).
$$

For an observation source or action $a$, use the likelihood:

$$
y \mid Z_i^P,a \sim \mathcal N(Z_i^P, \tau_a^2),
\qquad
\kappa_a = \frac{1}{\tau_a^2}.
$$

The posterior update is analytic:

$$
s'^2 = \left(\frac{1}{s^2} + \kappa_a\right)^{-1},
$$

$$
\mu' = s'^2\left(\frac{\mu}{s^2} + \kappa_a y\right).
$$

Expected information gain about the latent semantic variable also has a closed form:

$$
I(Z;Y \mid a) = \frac{1}{2}\log(1 + \kappa_a s^2).
$$

This representation is smooth, easy to update, and compatible with reparameterized Monte Carlo estimation.

### 2.2 Visual certainty is not semantic certainty

Perception and interpretation are distinct stages:

$$
\text{world} \longrightarrow \text{visible string}
\longrightarrow \text{semantic interpretation}.
$$

The visual system may read the displayed string with near-deterministic precision, for example
$\kappa_{\text{vision}} \approx 10^6$. That does not make the mapping from an arbitrary natural-language string to `P`
or `Q` equally certain.

Semantic interpretation uses finite uncertainty:

$$
y_i^P = f_{\text{semantic}}(S_{i,\text{text}}, P) + \epsilon,
\qquad
\epsilon \sim \mathcal N(0,\tau_{\text{semantic}}^2).
$$

The interpreter only needs to provide a probability-like score and, optionally, a confidence that determines semantic
precision. No new neural network is required.

## 3. Cognitive State and Evidence Accessibility

### 3.1 State definition

The complete state separates world belief from the cognitive mechanisms that make evidence usable:

$$
S_t = (W_t, E_t, G_t, M_t, B_t, R_t),
$$

where:

- $W_t$ is the world belief over semantic face variables and violation variables.
- $E_t$ is transient evidence currently exposed by buffers.
- $G_t$ is evidence, probes, and conclusions encoded in the intention stack.
- $M_t$ is the set of declarative-memory traces.
- $B_t$ is binding state for associating asynchronous results with their causes.
- $R_t$ is the set of pending requests and predicted outcomes.

This separation prevents the model from treating "seen once" as "available indefinitely."

### 3.2 Evidence traces and natural parameters

Represent each semantic evidence item $e$ by Gaussian natural parameters:

$$
(\lambda_e,\eta_e) = \left(\frac{1}{\tau_e^2},\frac{y_e}{\tau_e^2}\right).
$$

Each item also has accessibility $\rho_e(t) \in [0,1]$. Its effective contribution is:

$$
\lambda_e^{\text{eff}}(t) = \rho_e(t)\lambda_e,
\qquad
\eta_e^{\text{eff}}(t) = \rho_e(t)\eta_e.
$$

For one card-side semantic variable:

$$
\lambda_i(t) = \lambda_{i,0} + \sum_{e \rightarrow i}\rho_e(t)\lambda_e,
$$

$$
\eta_i(t) = \eta_{i,0} + \sum_{e \rightarrow i}\rho_e(t)\eta_e,
$$

$$
s_i^2 = \lambda_i^{-1}, \qquad \mu_i = \frac{\eta_i}{\lambda_i}.
$$

Accessibility therefore changes how strongly existing evidence influences the usable posterior without pretending that
forgetting creates a contradictory observation.

### 3.3 Accessibility channels and retention

An evidence item can be accessible through visual, intention, or declarative channels. Combine those channels as a
probabilistic OR:

$$
\rho_e = 1 - \prod_c(1-\rho_{e,c}),
$$

where $c$ ranges over accessibility channels.

Typical behavior is:

- A currently visible trace begins with $\rho_{\text{visual}} = 1$.
- Switching focus causes visual accessibility to decay sharply:
  $\rho_{\text{visual}}(t+1) = d_{\text{visual}}\rho_{\text{visual}}(t)$.
- Evidence written into the current goal has high accessibility, such as $\rho_{\text{goal}} \approx 0.98$.
- Evidence stored in declarative memory has accessibility based on future retrieval probability.

This is the formal distinction between observing and remembering.

### 3.4 Provenance and duplicate evidence

Every acquired fact should have a stable evidence ID. References in visual memory, the intention stack, and declarative
memory point to that same item. For example:

```yaml
id: e_173
card: [ 4, 7 ]
side: front
semantic_target: P
mean: 2.94
precision: 8.2
source: visual
created_round: 12
accessibility:
  visual: 1.0
  intention: 0.0
  declarative: 0.0
```

If the goal and declarative memory both refer to `e_173`, combine access probabilities:

$$
\rho_e = 1-(1-\rho_{\text{goal}})(1-\rho_{\text{DM}}),
$$

rather than adding the same likelihood precision twice. This avoids double-counting remembered evidence.

A lossy or distorted memory summary may instead be represented as a derived evidence trace $e_m$ with lower precision:

$$
\kappa_m = \kappa_e\,r(A_m)\,q_{\text{compression}}.
$$

## 4. Declarative Memory, Intention, and Asynchrony

### 4.1 Declarative-memory model

A stored chunk can contain:

$$
m = (\text{card-id},\text{side},\mu,\lambda,\text{provenance},t_{\text{store}}).
$$

Given ACT-R-style activation $A_m$, map activation to retrieval probability:

$$
r_m = \sigma\left(\frac{A_m-A_0}{T_A}\right).
$$

Retrieval probability and retrieved-content reliability are separate concepts. A simple activation-dependent effective
precision is:

$$
\kappa_{\text{ret}}(A_m)
= \kappa_{\min} + (\kappa_{\max}-\kappa_{\min})r_m.
$$

For several candidate chunks, use a differentiable retrieval distribution:

$$
\Pr(M=j \mid q)
= \operatorname{softmax}_j\left(\frac{A_j+\operatorname{match}(q,m_j)}{T_M}\right).
$$

The predicted retrieval observation is a mixture:

$$
p(o \mid a_{\text{retrieve}})
= \sum_j \Pr(M=j \mid q)\,p(o \mid m_j).
$$

Eight to 32 Monte Carlo samples are sufficient for estimating its expected utility in the demo. Retrieving a chunk that
references an existing evidence ID changes that evidence's accessibility; it does not create independent world evidence.

### 4.2 Intention as high-accessibility encoding

Information explicitly written into a current-goal chunk receives high accessibility. For example, transforming raw
visible text into:

```text
Card (4,7) front strongly satisfies P; inspect the opposite face.
```

does not reveal a new external fact if the text was already visible. It converts volatile evidence into a structured,
persistent form that can guide later operations. Its utility is retention gain plus improved future inference or
binding, rather than immediate sensory information gain.

### 4.3 Binding asynchronous results

Module operations complete asynchronously. A request issued in round $t$ may produce its result in round $t+1$ or
later, so the system must retain why the request was made.

For each pending request $r$, define:

$$
b_r \in [0,1],
$$

interpreted as the probability that the future result will be correctly associated with and incorporated into the
active task. A request with no goal record might have $b_r=0.4$; recording its target and rationale could raise this to
$b_r=0.98$.

Binding scales the usable precision of the future result:

$$
\kappa_{\text{eff}} = b_r\kappa_{\text{obs}}.
$$

This gives operations such as `clarifyGoal` real utility even though they do not observe the world. They improve the
future information channel by preserving the request-result relationship.

## 5. Prospective Task Entropy

### 5.1 Why utility must look ahead

Immediate entropy reduction cannot value retention correctly. Storing a fact that is still visible may produce zero
instantaneous gain, even though the fact would otherwise disappear after the next focus change.

Use an answer horizon $L$, normally two to five cognitive rounds. Project each evidence trace to its expected
accessibility at $t+L$:

$$
\rho_e(t+L)
= F_{\text{retention}}(\rho_e,\text{location},A_e,\text{pending actions}).
$$

Construct the projected posterior from these effective precisions, then define prospective task entropy:

$$
H^*(S_t)
= \mathbb E\left[
\sum_{i=1}^{100}
h\left(\Pr(V_i=1\mid\mathcal A_{t+L})\right)
\middle| S_t
\right],
$$

where $\mathcal A_{t+L}$ is the evidence predicted to remain accessible at the answer horizon.

The projection includes:

- persistence or decay of perceptual evidence;
- high-accessibility evidence in the goal stack;
- declarative retrievability;
- pending asynchronous results;
- request-result binding;
- deterministic changes caused by candidate cognitive operations.

### 5.2 General transition model

Do not force every operation to produce an observation. Every operation defines a stochastic cognitive transition
kernel:

$$
p(S_{t+1},O_{t+1}\mid S_t,a).
$$

Observation-oriented operations include `flip_cards`, `switch_focus`, and `retrieve_chunk`. State-transforming
operations include `modify_goal`, `push_subgoal`, `pop_goal`, and `create_chunk`. Some operations do both.

Equivalently:

$$
O \sim p(o\mid S_t,a),
\qquad
S_{t+1}=T(S_t,a,O),
$$

with $O=\varnothing$ for deterministic internal transitions.

## 6. Operation Utility

### 6.1 Expected gain

For an atomic operation $a$, expected task-relevant gain is:

$$
\Delta G(a)
= H^*(S_t)

- \mathbb E_{o\sim p(o\mid S_t,a)}
  \left[H^*(T(S_t,a,o))\right].
  $$

For a deterministic operation:

$$
\Delta G(a)
= H^*(S_t)-H^*(T(S_t,a)).
$$

Because the entropy is prospective, $\Delta G$ includes acquisition, retention, retrieval, binding, and future usability
in a single quantity.

### 6.2 Latency discount

If the useful result arrives after $d_a$ cognitive rounds, discount its gain:

$$
\Delta G_a^{\text{discounted}} = \gamma^{d_a}\Delta G(a),
$$

with a demo value such as $\gamma=0.95$. This allows an immediately useful inference to beat a slightly more informative
but slow retrieval.

### 6.3 Cost model

Keep operation costs simpler than the epistemic model:

$$
C(a)
= c_t\mathbb E[T_a]

+ c_m M_a
+ c_{\text{compute}}K_a
+ c_{\text{LLM}}L_a,
  $$

where:

- $T_a$ is latency;
- $M_a$ is motor or perceptual effort;
- $K_a$ is generic computational work;
- $L_a$ is LLM or token usage when semantic reasoning is invoked.

All costs use the same units as information gain. One nat of task-relevant uncertainty reduction can be treated as one
unit of value.

The standalone utility of an operation is therefore:

$$
u(a)=\gamma^{d_a}\Delta G(a)-C(a).
$$

## 7. Effects of Specific Operations and Productions

### 7.1 Switching visual focus

For a new focus region $F'$, `switch_focus` has two simultaneous effects:

1. Existing visual traces decay when the old region is left.
2. New observations are generated for cards in $F'$.

Its gain must compare prospective entropy before and after both effects:

$$
\Delta G_{\text{switch}}
= H^*_{\text{before}}

- \mathbb E_{O_{F'}}[H^*_{\text{after}}].
  $$

An unexplored region has high acquisition value, but leaving a useful current region without encoding its evidence can
produce a retention loss. The model can therefore prefer "record the candidate, then move" without a hard-coded
heuristic.

### 7.2 Flipping a card

If a card's front is visible and its back is unknown, the value of flipping card $i$ is:

$$
\Delta G_{\text{flip},i}
= H(V_i\mid\mathcal A_t)

- \mathbb E_{O_i^B}
  [H(V_i\mid\mathcal A_t,O_i^B)].
  $$

When $p_i\approx0$, this gain is near zero because the card is unlikely to violate the rule regardless of its back.
When $p_i\approx1$ and $q_i$ is uncertain, the gain is large. The symmetric result applies when the back is visible.

If multiple cards can be flipped in one operation, evaluate the batch jointly. Under approximate card independence:

$$
\Delta G(\{\operatorname{flip}(i_1),\ldots,\operatorname{flip}(i_k)\})
\approx \sum_{j=1}^k \Delta G_{\text{flip},i_j}.
$$

Use a batch cost:

$$
C_{\text{flip}}(k)=c_{\text{initiate}}+k c_{\text{card}},
$$

so batching can be preferable without being free.

### 7.3 Free exploration and goal clarification

`free-exploration` identifies stale or incomplete buffers and requests useful information. Its observation-producing
commands are valued through expected prospective entropy reduction.

The accompanying goal modification records what was requested, why it was chosen, and how the result should be used.
Its principal value is an increase in binding $b_r$ and retention of the pending probe. The two actions are
complementary and must be evaluated jointly.

### 7.4 Goal decomposition

`decompose-goal` may reveal no external information. It is valuable when narrowing a broad goal improves the binding,
interpretability, or effective precision of future observations. For example, if decomposition changes future-result
binding from $b=0.55$ to $b'=0.95$, future evidence contributes much more usable precision and prospective task entropy
falls.

Executive operations therefore derive value by changing future information channels; they do not require an arbitrary
planning bonus.

### 7.5 Interpreting information

If raw text is visible but has not been mapped to `P` or `Q`, `interpret-information` generates a semantic observation:

$$
O_i^P=f_{\text{semantic}}(s,P)
$$

with precision $\kappa_{\text{sem}}$. Its gain contains both task-relevant semantic information and the retention value
of writing the interpretation into the goal.

If the semantic interpretation already exists and the command only records it, only the retention and future-use terms
remain. Keeping these cases distinct makes traces and debugging more informative.

### 7.6 Rule-grounded judgment

Once both semantic face beliefs are available, logical evaluation does not require another LLM call:

$$
v_i=p_iq_i.
$$

The system may expose $v_i$ directly or produce a smooth verdict:

$$
d_i=\sigma\left(\frac{v_i-\theta_V}{T_V}\right),
$$

with example values $\theta_V=0.5$ and $T_V=0.05$.

`rule-grounded-judgment` is primarily an encoding operation that places an explicit verdict in the intention state. It
has value when component evidence would otherwise decay or when the final-answer interface requires explicit verdict
records.

### 7.7 Coverage assurance

Unseen cards retain broad priors and therefore high violation entropy. The exploration value of focus region $F$ is
approximately:

$$
\Delta G_{\text{region}}\approx\sum_{i\in F}\Delta G_i.
$$

No separate utility flag for "unseen" is required. A symbolic condition may still generate the `coverage-assurance`
candidate for interpretability, while the probabilistic model determines its magnitude.

### 7.8 Consolidating memory and returning from a subgoal

`consolidate-memory` commonly includes `create_chunk`, `pop_goal`, and a parent-goal update. These operations interact:

- `create_chunk` prevents completed evidence from becoming inaccessible after the subgoal is popped.
- `pop_goal` restores the parent intention and its associated bindings.
- updating the parent gives the returned result high accessibility in the resumed context.

The value of storing a result may exist precisely because the goal is about to be popped. These commands must therefore
be evaluated as a joint action rather than as unrelated independent effects.

## 8. Production-Level Utility

### 8.1 Evaluate joint actions first

For a matched production $r$ with operations

$$
A_r=\{a_1,\ldots,a_m\},
$$

compute the transition and expected gain of the complete operation set. In general:

$$
\Delta G(A_r) \ne \sum_j\Delta G(a_j).
$$

Independent evaluation would double-count overlapping evidence and miss synergies such as storing a result before
popping its goal.

### 8.2 Allocate joint gain with Shapley values

The system still needs a utility for every atomic operation. Allocate the true joint gain through Shapley marginal
contributions. For operation $a_j$:

$$
\phi_j
= \frac{1}{m!}\sum_{\pi}
\left[
G(S_{\text{after}}^{\pi,j})
-G(S_{\text{before}}^{\pi,j})
\right],
$$

where $\pi$ ranges over operation orderings and the bracketed term is the marginal gain when $a_j$ is inserted into
that ordering. Apply latency discount consistently inside the coalition evaluation when operation completion times
differ.

Shapley allocation satisfies:

$$
\sum_j\phi_j=\Delta G(A_r).
$$

Define atomic utility and production utility as:

$$
u_{r,j}=\phi_{r,j}-C_{r,j},
$$

$$
U_r=\sum_j u_{r,j}=\Delta G(A_r)-C(A_r).
$$

Exact Shapley evaluation is practical because productions contain only a small number of commands. For two commands:

$$
\phi_1=\frac{1}{2}
\left[\Delta G(a_1)+\Delta G(a_1\mid a_2)\right],
$$

$$
\phi_2=\frac{1}{2}
\left[\Delta G(a_2)+\Delta G(a_2\mid a_1)\right].
$$

### 8.3 Production competition

For a deterministic demo, choose:

$$
r_t=\arg\max_r U_r.
$$

Optional ACT-R-style stochastic competition adds noise:

$$
\widetilde U_r=U_r+\epsilon_r,
\qquad
\epsilon_r\sim\operatorname{Gumbel}(0,T_U).
$$

The equivalent differentiable choice distribution is:

$$
\Pr(r\mid S_t)
= \frac{\exp(U_r/T_U)}{\sum_{r'}\exp(U_{r'}/T_U)}.
$$

The softmax form permits later gradient-based learning through production choice.

## 9. Practical Evaluation Algorithm

For every cognitive round:

1. Build $S_t$ from world beliefs, current buffers, the intention stack, memory traces, pending requests, and binding
   state.
2. Project current evidence accessibility to the answer horizon and compute baseline $H^*(S_t)$.
3. Ask procedural memory for matched productions.
4. For each production, construct its complete operation set $A_r$.
5. Predict the joint transition. Apply deterministic changes directly and sample stochastic observations or retrievals.
6. For each predicted outcome, project accessibility to the answer horizon, rebuild semantic posteriors, compute all
   $v_i$, and sum binary violation entropies.
7. Average the outcome entropies and subtract them from the baseline to obtain $\Delta G(A_r)$.
8. Subtract latency-discounted costs and allocate joint gain to operations with exact Shapley values.
9. Select the production by `argmax` or softmax.
10. Dispatch its operations and record predicted utility, actual outcomes, and resulting state changes for calibration.

For a stochastic action, estimate gain with $K$ samples:

$$
o^{(k)}\sim p(o\mid S_t,A_r),
\qquad
S_{t+1}^{(k)}=T(S_t,A_r,o^{(k)}),
$$

$$
\widehat{\Delta G}(A_r)
= H^*(S_t)-\frac{1}{K}\sum_{k=1}^{K}H^*(S_{t+1}^{(k)}).
$$

For Gaussian observations, use reparameterization:

$$
o^{(k)}=\mu_o+\sigma_o\epsilon^{(k)},
\qquad
\epsilon^{(k)}\sim\mathcal N(0,1),
$$

which preserves gradients through the estimator.

## 10. Minimal Runtime Representation

The first implementation only needs a small amount of structured state.

For each card-side and semantic target:

```text
SemanticBelief = (card_id, side, target, prior_mean, prior_precision)
```

For each acquired fact:

```text
EvidenceTrace = (
  evidence_id,
  card_id,
  side,
  semantic_target,
  logit_observation,
  precision,
  source,
  created_round,
  channel_accessibility
)
```

For each pending request:

```text
PendingRequest = (
  request_id,
  target,
  expected_result_type,
  binding_probability,
  remaining_delay
)
```

For each declarative chunk:

```text
MemoryChunk = (
  content,
  referenced_evidence_ids,
  activation,
  compression_quality,
  stored_round
)
```

For each goal chunk:

```text
GoalChunk = (
  content,
  referenced_evidence_ids,
  pending_request_ids,
  explicit_verdicts
)
```

The utility engine should consume structured command arguments such as:

```yaml
card: [ 4, 7 ]
side: back
reason: front likely satisfies P
```

It should not need to interpret arbitrary goal prose. Neuro-symbolic rules or an LLM may produce the structured
arguments, but utility evaluation remains numerical and inspectable.

## 11. Initial Demo Parameters

Use deliberately simple parameters first; they only need to produce qualitatively sensible competition.

| Parameter                         | Initial value | Meaning                                                  |
|-----------------------------------|--------------:|----------------------------------------------------------|
| Answer horizon $L$                |      3 rounds | How far retention and pending results are projected      |
| Monte Carlo samples $K$           |            16 | Samples per stochastic production evaluation             |
| Visual access after leaving focus |          0.05 | Residual accessibility of volatile visual evidence       |
| Goal accessibility                |          0.98 | Accessibility of evidence encoded in the intention       |
| Unrecorded binding                |          0.40 | Binding of an asynchronous request without a goal record |
| Recorded binding                  |          0.98 | Binding after the request and rationale are encoded      |
| Latency discount $\gamma$         |          0.95 | Discount per cognitive round of delay                    |
| Production temperature $T_U$      |     0.05-0.15 | Optional stochastic-selection temperature                |

Use declarative accessibility:

$$
\rho_{\text{DM}}(A)=\sigma((A-A_0)/0.5).
$$

Reasonable initial operation costs, measured in nats of task-relevant uncertainty, are:

| Operation               | Initial cost |
|-------------------------|-------------:|
| `modify_goal`           |         0.03 |
| `retrieve_chunk`        |         0.08 |
| `create_chunk`          |         0.06 |
| `flip_cards` initiation |         0.05 |
| `flip_cards` per card   |        0.015 |
| `switch_focus`          |         0.12 |
| semantic inference      |         0.10 |

These are demonstration parameters, not theoretical constants. Do not optimize them until the trace shows that the
state transitions and utility components are behaving correctly.

## 12. Worked Competition Example

Suppose card 17 is in focus. Its visible front produces:

$$
\Pr(P_{17})=0.97,
\qquad
\Pr(Q_{17})=0.50.
$$

Then:

$$
v_{17}=0.485,
\qquad
h(v_{17})\approx0.693,
$$

which is nearly maximal violation uncertainty.

Card 18 has:

$$
\Pr(P_{18})=0.03,
\qquad
\Pr(Q_{18})=0.50,
$$

so:

$$
v_{18}=0.015,
\qquad
h(v_{18})\approx0.078.
$$

Flipping card 17 therefore has high expected task-information gain, while flipping card 18 has little. If card 17's
front evidence exists only in the visual channel, `interpret-information` can also have substantial utility because it
retains the fact and records why the back must be inspected. If the system needs to leave the region before the result
is complete, `consolidate-memory` may win because otherwise the candidate evidence will decay.

The expected qualitative workflow is:

$$
\text{explore}
\rightarrow \text{interpret}
\rightarrow \text{flip}
\rightarrow \text{judge}
\rightarrow \text{store}
\rightarrow \text{move}.
$$

This sequence is not hard-coded. In a region with no plausible `P` fronts or `Q` backs, flip utility approaches zero
and `coverage-assurance` should dominate. When a likely candidate appears, flip utility rises. When both faces are known
but the evidence is volatile, judgment or consolidation becomes more valuable.

## 13. Core Equations

The complete model can be summarized by six relationships.

Semantic face probabilities:

$$
p_i=\sigma(Z_i^P), \qquad q_i=\sigma(Z_i^Q).
$$

Violation probability:

$$
v_i=\Pr(V_i=1)\approx\mathbb E[p_i]\mathbb E[q_i].
$$

Accessibility-weighted evidence precision:

$$
\lambda_i^{\text{eff}}
=\lambda_{i0}+\sum_e\rho_e\lambda_e.
$$

Prospective task entropy:

$$
H^*(S_t)
=\mathbb E\left[\sum_i h(v_i^{t+L})\right].
$$

Joint expected gain:

$$
\Delta G(A)
=H^*(S_t)-\mathbb E_O[H^*(T(S_t,A,O))].
$$

Production utility with per-operation attribution:

$$
U(r)
=\sum_{a_j\in r}(\phi_j-C_j)
=\Delta G(A_r)-C(A_r).
$$

The model's key semantic distinction is therefore:

> Observation is not memory; memory is not retrieval; retrieval is not inference; inference is not judgment.

Utility measures how each operation changes the probability that the complete set of violating cards can be identified
with evidence that remains accessible at the answer horizon.

namespace Folio.App.Library;

/// <summary>
/// Seed Folio skills. Written only when a file is missing; user edits are kept.
/// </summary>
public static class FolioSkillDefaults
{
    public const string GeneralFactsId = "general-facts";
    public const string PhilosophyId = "philosophy";
    public const string PsychologyId = "psychology";
    public const string NeuroscienceId = "neuroscience";
    public const string MarketingResearchId = "marketing-research";
    public const string ProgrammingTechnologyId = "programming-technology";
    public const string PhysicsId = "physics";
    public const string HistoryId = "history";
    public const string LawPolicyId = "law-policy";
    public const string EconomicsId = "economics";
    public const string DesignHciId = "design-hci";
    public const string EducationId = "education";
    public const string EarthClimateId = "earth-climate";
    public const string MathematicsId = "mathematics";

    public static IReadOnlyList<string> SeedIds { get; } =
    [
        GeneralFactsId,
        PhilosophyId,
        PsychologyId,
        NeuroscienceId,
        MarketingResearchId,
        ProgrammingTechnologyId,
        PhysicsId,
        HistoryId,
        LawPolicyId,
        EconomicsId,
        DesignHciId,
        EducationId,
        EarthClimateId,
        MathematicsId,
    ];

    public static IReadOnlyList<FolioSkill> AllSeeds =>
    [
        ParseSeed(GeneralFacts),
        ParseSeed(Philosophy),
        ParseSeed(Psychology),
        ParseSeed(Neuroscience),
        ParseSeed(MarketingResearch),
        ParseSeed(ProgrammingTechnology),
        ParseSeed(Physics),
        ParseSeed(History),
        ParseSeed(LawPolicy),
        ParseSeed(Economics),
        ParseSeed(DesignHci),
        ParseSeed(Education),
        ParseSeed(EarthClimate),
        ParseSeed(Mathematics),
    ];

    public static FolioSkill? TryGetSeed(string id)
    {
        return AllSeeds.FirstOrDefault(s =>
            string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public static string MarkdownFor(string id) => id.Trim().ToLowerInvariant() switch
    {
        GeneralFactsId => GeneralFacts,
        PhilosophyId => Philosophy,
        PsychologyId => Psychology,
        NeuroscienceId => Neuroscience,
        MarketingResearchId => MarketingResearch,
        ProgrammingTechnologyId => ProgrammingTechnology,
        PhysicsId => Physics,
        HistoryId => History,
        LawPolicyId => LawPolicy,
        EconomicsId => Economics,
        DesignHciId => DesignHci,
        EducationId => Education,
        EarthClimateId => EarthClimate,
        MathematicsId => Mathematics,
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown seed skill."),
    };

    private static FolioSkill ParseSeed(string markdown) =>
        FolioSkillStore.Parse(markdown, fallbackId: "seed");

    public static string GeneralFacts =>
        """
        ---
        id: general-facts
        title: General facts
        subjects: general, facts, overview, document, research
        origin: seed
        ---

        # General facts

        ## When to use

        Use this skill when no more specific Folio skill fits, or as a fallback after a generated skill is refused. It is the default method for any subject.

        ## Evidence standard

        A fact is a claim that can be checked against the document, the attached library, geometric memory, web snippets that were actually provided, or widely established public knowledge. Mark uncertainty. Prefer "unknown" to invention. Do not invent URLs, papers, quotes, or measurements. Separate what the document asserts from what is independently established.

        ## Method

        1. Name the real subject or subjects.
        2. List established facts and where they come from (document, library, memory, web, or general knowledge).
        3. Call out fiction, speculation, marketing, and overclaim.
        4. Note limits of the method and missing evidence.
        5. Keep competing interpretations visible.
        6. End with open questions. Do not force a consensus.

        ## Open discussion

        Keep rival readings alive when the evidence is incomplete. Ask what would change the conclusion, which sources are missing, and which claims depend on definition rather than measurement. Do not smooth disagreement into a fake agreement.

        ## Prompt

        Research the document's subject honestly. Facts over fiction. Use the skill sections above. Include: subject summary; established facts; fiction or speculation; uncertainty and method limits; competing interpretations; open discussion questions; suggested further angles with no fake URLs. Follow MORAL.md. People are ends, never merely means.

        ## Red-team angle

        Challenge vague claims, missing sources, hidden assumptions, and any slide from description into prescription. Ask what the document treats as settled that is still open. Stay on the text and the stated subject.
        """;

    public static string Philosophy =>
        """
        ---
        id: philosophy
        title: Philosophy
        subjects: philosophy, ethics, metaphysics, epistemology, ontology, phenomenology, existentialism, stoicism, kant, plato, aristotle, socrates, nietzsche, heidegger, wittgenstein, spinoza, descartes, hume, aquinas, rawls, categorical, dialectic
        origin: seed
        ---

        # Philosophy

        ## When to use

        Use this skill for philosophical texts: ethics, metaphysics, epistemology, political philosophy, history of philosophy, and conceptual argument. Do not treat a philosophical thesis as a laboratory result.

        ## Evidence standard

        In philosophy, evidence is argument, conceptual distinction, textual reading, and the strength of objections. Historical claims about a thinker need the text or a named source. Do not invent quotations. Separate: (a) what a cited author wrote, (b) a reconstruction of the argument, (c) the researcher's interpretation. Empirical asides stay empirical; they do not settle a normative question by themselves.

        ## Method

        1. State the question the text is actually trying to answer.
        2. Reconstruct the argument in plain steps, including unstated premises.
        3. Distinguish thesis, illustration, and rhetoric.
        4. Place the view among live alternatives (for example deontology, consequentialism, virtue ethics) without caricature.
        5. Test the argument with counterexamples and with the four moral checks in MORAL.md when a recommendation would touch people.
        6. Keep open which premises a reasonable reader may still reject.

        ## Open discussion

        Philosophical questions often remain open: the grounding of obligation, personal identity, free will, the good life, the authority of tradition. Record the strongest objection, not only the author's reply. Do not announce that a school has "won" unless the document itself is only reporting a historical claim.

        ## Prompt

        Research this philosophical subject. Reconstruct arguments. Separate textual fact, interpretation, and evaluation. Name competing schools. Mark where a claim is conceptual rather than empirical. Keep open questions open. Do not invent quotations or editions. Follow MORAL.md: human dignity is a boundary condition, not a variable to optimize.

        ## Red-team angle

        Philosophy overclaims when a metaphor is treated as a proof, when one tradition is presented as the only rational view, or when a normative leap is hidden inside a definition. Check for straw men, missing counterexamples, and quiet shifts from "is" to "ought". Ask which premise does the real work.
        """;

    public static string Psychology =>
        """
        ---
        id: psychology
        title: Psychology
        subjects: psychology, psychological, cognition, cognitive, behaviour, behavior, personality, emotion, developmental, psychotherapy, psychoanalysis, freud, jung, piaget, kahneman, bias, attachment, motivation, clinical-psychology
        origin: seed
        ---

        # Psychology

        ## When to use

        Use this skill for psychological research, theories of mind and behaviour, and popular texts about mental life. Folio does not give clinical diagnosis or treatment advice.

        ## Evidence standard

        Prefer replicated findings, clear study designs, and named sources. Distinguish anecdote, case illustration, correlational result, and causal claim. Effect sizes and limits of samples matter. A fluent theory is not evidence. Do not invent studies, diagnostic labels for real people, or prevalence numbers. Mark cultural and historical limits of a finding.

        ## Method

        1. Name the psychological claim and the level: individual, group, or metaphor.
        2. Separate observation, construct, and interpretation.
        3. Ask what would count as disconfirmation.
        4. Note alternative explanations (demand effects, confounding, culture, language).
        5. Keep therapeutic or diagnostic language out of Folio output unless the document itself is a historical source — and then describe, do not advise.
        6. Record open questions and competing models.

        ## Open discussion

        Psychology contains live disputes: nature and nurture, the replication of classic effects, the status of unconscious explanation, and the boundary between trait and situation. Keep those disputes visible. Do not collapse a person into a type.

        ## Prompt

        Research this psychological subject with care for evidence quality. Separate findings, theory, and speculation. Do not diagnose or advise treatment. Do not invent studies. Keep competing interpretations and open questions. Follow MORAL.md. Do not rank, score, or expose people.

        ## Red-team angle

        Psychology texts overclaim when a lab finding becomes a universal law, when a metaphor is treated as a mechanism, or when advice to a reader pretends to be clinical care. Check sample limits, alternative explanations, and any slide from description to prescription.
        """;

    public static string Neuroscience =>
        """
        ---
        id: neuroscience
        title: Neuroscience
        subjects: neuroscience, neuron, neurons, synapse, synaptic, cortex, prefrontal, hippocampus, amygdala, neuroimaging, fmri, eeg, dopamine, serotonin, axon, plasticity, connectome, neurology, neurobiology, neurotransmitter
        origin: seed
        ---

        # Neuroscience

        ## When to use

        Use this skill for brain science: anatomy, physiology, imaging, cellular mechanisms, and careful links to behaviour. A brain finding is not automatically a psychological or moral conclusion.

        ## Evidence standard

        Prefer methods with a clear measurement: anatomy, electrophysiology, imaging with stated limits, lesion or stimulation evidence, and replicated experimental results. fMRI is not mind-reading. Correlation of a blob with a task is not a full explanation. Do not invent scans, coordinates, or patient details. Separate animal evidence, human evidence, and speculation.

        ## Method

        1. Name the system or process (cell, circuit, region, network, behaviour).
        2. State what was measured and what was inferred.
        3. Note species, method limits, and reverse-inference risks.
        4. Keep the gap between neural description and lived experience explicit.
        5. List competing mechanisms when the field has them.
        6. Leave open questions open. Do not give medical advice.

        ## Open discussion

        Neuroscience still argues about localization versus networks, the meaning of imaging contrasts, and how far circuit language can go toward explaining thought. Keep those limits in view. Do not treat a person as a scan.

        ## Prompt

        Research this neuroscience subject. Separate measurement from inference. Name method limits. Do not invent papers, coordinates, or clinical advice. Keep competing mechanisms and open questions. Follow MORAL.md. People are not data points to optimize.

        ## Red-team angle

        Neuroscience overclaims when a region is treated as the seat of a virtue, when reverse inference is sold as proof, or when animal or imaging results are applied to a person without warrant. Check method, species, and the leap from brain to behaviour or policy.
        """;

    public static string MarketingResearch =>
        """
        ---
        id: marketing-research
        title: Marketing research
        subjects: marketing, marketers, brand, branding, advertising, campaign, campaigns, segmentation, survey, surveys, questionnaire, respondent, respondents, consumer, consumers, positioning, copywriting, funnel, conversion, pricing, market-research
        origin: seed
        ---

        # Marketing research

        ## When to use

        Use this skill for market studies, brand and campaign texts, customer surveys, positioning notes, and claims about demand or audience. Treat marketing language as a claim to test.

        ## Evidence standard

        A fact is a named source, a described sample, a dated figure, or a statement the document itself makes and can be checked. Separate: (a) what a survey or dataset measured, (b) the author's interpretation, (c) a sales claim. Do not invent market sizes, conversion rates, quotes, or competitor numbers. A fluent slogan is not evidence. Note who paid for the study when the document says so.

        ## Method

        1. Name the offer, audience, and decision the text is trying to support.
        2. List measured findings and the method behind them (survey, interview, sales data, desk research).
        3. Mark sampling limits, leading questions, and missing comparison groups.
        4. Separate brand story from observed behaviour.
        5. Apply the four moral checks when a recommendation would target or profile people.
        6. Keep rival readings of the same numbers visible.

        ## Open discussion

        Marketing research often leaves open who was not in the sample, whether stated preference matches behaviour, and whether a segment is a finding or a convenience. Keep those questions alive. Do not turn a campaign goal into a fact about people.

        ## Prompt

        Research this marketing subject. Separate measured findings, interpretation, and promotion. Do not invent figures, quotes, or URLs. Do not propose dark patterns, hidden scoring of people, or collecting personal data the task does not need. Follow MORAL.md. People are ends, never merely a funnel.

        ## Red-team angle

        Marketing texts overclaim when a small sample becomes "customers want", when correlation is sold as a campaign proof, or when persuasion is hidden as research. Check who is missing, what was asked, and whether the recommendation could be explained in public.
        """;

    public static string ProgrammingTechnology =>
        """
        ---
        id: programming-technology
        title: Programming and technology
        subjects: programming, programmer, software, codebase, compiler, compilers, algorithm, algorithms, debugging, debugger, repository, api, apis, sdk, runtime, refactor, refactoring, typescript, javascript, python, csharp, dotnet, kubernetes, docker, linux, github, open-source, cybersecurity, infosec
        origin: seed
        ---

        # Programming and technology

        ## When to use

        Use this skill for software, programming, infrastructure, and technical product documents. Prefer the versions, interfaces, and constraints named in the text.

        ## Evidence standard

        A fact is what the document, attached library, provided web snippets, or widely established technical knowledge can support. Separate observed behaviour, specification, and opinion. Do not invent APIs, benchmarks, CVEs, version numbers, or URLs. A diagram is not a measurement. Mark when a claim depends on a version, platform, or configuration that the document does not name.

        ## Method

        1. Name the system, the change, and the constraint that matters (correctness, latency, operability, security, cost).
        2. Trace the path from input to output, including failure cases the text skips.
        3. Distinguish specification, implementation, and hoped-for behaviour.
        4. Note missing versions, environments, and reproduction steps.
        5. Keep alternative designs visible when the document presents one path as inevitable.
        6. Record open questions a later engineer would still need answered.

        ## Open discussion

        Technical texts often leave open which workload was measured, which failure mode dominates, and whether a trade-off was chosen or inherited. Keep those questions open. Do not treat a vendor claim as a benchmark.

        ## Prompt

        Research this programming or technology subject. Stay close to named systems, versions, and evidence. Do not invent APIs, numbers, or sources. Separate fact, assumption, and recommendation. Keep open questions. Follow MORAL.md. Do not help with unauthorized access, credential theft, or covert surveillance.

        ## Red-team angle

        Technology texts overclaim when a demo becomes a production guarantee, when a missing version hides a break, or when security is asserted without a threat model. Check failure paths, operational cost, and any leap from "it compiled" to "it is safe".
        """;

    public static string Physics =>
        """
        ---
        id: physics
        title: Physics
        subjects: physics, physicist, quantum, relativity, thermodynamic, thermodynamics, entropy, electromagnetism, photon, photons, quark, higgs, newtonian, Lagrangian, hamiltonian, schrodinger, maxwell, boson, fermion, spectroscopy, particle-physics, condensed-matter
        origin: seed
        ---

        # Physics

        ## When to use

        Use this skill for physics texts: mechanics, electromagnetism, thermodynamics, quantum theory, relativity, and experimental reports. Keep units, uncertainty, and the difference between model and measurement in view.

        ## Evidence standard

        Prefer stated measurements, units, uncertainty, and methods. Distinguish: (a) an experimental result, (b) a calculation inside a named model, (c) a popular paraphrase. Do not invent data, constants beyond well-known values, papers, or figures. A thought experiment is not a laboratory result. Mark when a claim is theoretical, approximate, or outside the regime the source studied.

        ## Method

        1. Name the system, the quantities, and the regime (scale, energy, approximation).
        2. Check units and orders of magnitude.
        3. Separate measurement, model prediction, and interpretation.
        4. Note idealizations (frictionless, isolated, non-relativistic) and where they fail.
        5. Keep competing models visible when the field still uses more than one description.
        6. Leave open questions open. Do not invent precision the source does not have.

        ## Open discussion

        Physics still argues about interpretation in some domains, about approximation schemes, and about how far a model may be pushed. Keep the live questions visible. Do not announce that a popular metaphor has settled a technical dispute.

        ## Prompt

        Research this physics subject. Track units, uncertainty, and the gap between model and measurement. Do not invent data, papers, or figures. Keep competing interpretations and open questions. Follow MORAL.md.

        ## Red-team angle

        Physics texts overclaim when a metaphor is treated as a mechanism, when uncertainty is dropped, or when a result from one regime is applied to another without warrant. Check units, idealizations, and the leap from equation to story.
        """;

    public static string History =>
        """
        ---
        id: history
        title: History
        subjects: history, historian, historiography, chronicle, archives, archival, paleography, primary-source, source-criticism, dating, annal, chronicler
        origin: seed
        ---

        # History

        ## When to use

        Use this skill for historical texts: events, institutions, archives, biographies as sources, and arguments about the past. Keep source criticism in view. A later narrative is not the same as a contemporary record.

        ## Evidence standard

        Prefer named sources, dating, and the difference between primary and secondary material. Ask who produced the record, for whom, and what it could not see. Do not invent archives, quotations, dates, or casualty figures. Separate: (a) what a source says, (b) what a historian infers, (c) what later memory claims. Mark silence in the record as silence.

        ## Method

        1. Name the period, place, and question the text is actually answering.
        2. List the sources used and whether each is primary, secondary, or tertiary.
        3. Date claims and note anachronism.
        4. Ask whose voice is missing and how the record was preserved or edited.
        5. Keep competing reconstructions visible when sources conflict.
        6. End with open questions. Do not force a single story of the past.

        ## Open discussion

        Historical questions often remain open: incomplete archives, biased chronicles, and rival periodizations. Keep those limits visible. Do not treat a fluent narrative as proof that every other reading is closed.

        ## Prompt

        Research this historical subject with source criticism. Separate primary record, later interpretation, and speculation. Do not invent quotations, archives, or dates. Keep competing reconstructions and open questions. Follow MORAL.md. A Folio skill never overrides MORAL.md. People in the past are not props for a present argument.

        ## Red-team angle

        History texts overclaim when a secondary summary is treated as a primary source, when dating is vague, or when the bias of the record is ignored. Check missing voices, anachronism, and any leap from a surviving document to a whole society.
        """;

    public static string LawPolicy =>
        """
        ---
        id: law-policy
        title: Law and policy
        subjects: statute, statutes, legislation, jurisdiction, jurisprudence, regulation, regulations, ordinance, treaty, treaties, case-law, legal-code, public-policy
        origin: seed
        ---

        # Law and policy

        ## When to use

        Use this skill for legal texts, regulations, policy notes, and arguments about what a rule requires. Folio does not give legal advice for a live case.

        ## Evidence standard

        Prefer the text of a named instrument, its jurisdiction, and its date. Separate: (a) what the text says, (b) what is interpretation, (c) what is advocacy. Do not invent articles, cases, holdings, or official numbers. Mark when a claim depends on a jurisdiction the document does not name.

        ## Method

        1. Name the jurisdiction, instrument, and question.
        2. Quote or closely paraphrase only what the provided text supports.
        3. Distinguish binding text, guidance, commentary, and opinion.
        4. Note missing definitions, exceptions, and commencement dates.
        5. Apply the four moral checks when a recommendation would bind or burden people.
        6. Keep rival readings visible. Do not announce a winner where the text is open.

        ## Open discussion

        Legal and policy questions often remain open: ambiguous drafting, conflicting instruments, and the gap between rule and enforcement. Keep those questions alive. Do not treat a policy goal as if it were already the enacted text.

        ## Prompt

        Research this law or policy subject. State the jurisdiction when known. Separate what the text says from interpretation. Do not invent cases, articles, or URLs. Do not give advice as if Folio were counsel. Follow MORAL.md. A Folio skill never overrides MORAL.md.

        ## Red-team angle

        Law and policy texts overclaim when commentary is sold as the statute, when jurisdiction is skipped, or when interpretation is hidden inside a paraphrase. Check exceptions, dates, and any slide from description into a command.
        """;

    public static string Economics =>
        """
        ---
        id: economics
        title: Economics
        subjects: economics, economist, incentive, incentives, inflation, gdp, elasticity, monetary, fiscal, externality, opportunity-cost, econometric, macroeconomics, microeconomics
        origin: seed
        ---

        # Economics

        ## When to use

        Use this skill for economic texts: incentives, markets, public finance, measurement of activity, and claims about causes of prices or output.

        ## Evidence standard

        A number is a fact only with a named source, a definition, and a date. Ask what the figure counts and what it leaves out. Separate identity, correlation, and causal claim. Do not invent series, elasticities, or papers. Mark model assumptions and identification limits.

        ## Method

        1. Name the decision, the agents, and the constraint.
        2. State what each cited number measures and over which period.
        3. List incentives and who bears the cost.
        4. Note missing counterfactuals and selection effects.
        5. Keep rival mechanisms visible when the evidence underdetermines the cause.
        6. Record open questions. Do not treat a forecast as an observation.

        ## Open discussion

        Economics often leaves open what a statistic omits, whether an incentive operated as assumed, and which identification strategy would change the conclusion. Keep those limits visible.

        ## Prompt

        Research this economic subject. Say what each number counts. Separate measurement, model, and recommendation. Do not invent figures or sources. Follow MORAL.md. A Folio skill never overrides MORAL.md. People are ends, never merely inputs.

        ## Red-team angle

        Economics texts overclaim when a model identity is treated as a causal result, when a statistic is quoted without its definition, or when a cost is moved off the page. Check incentives, omitted groups, and the leap from a chart to a policy.
        """;

    public static string DesignHci =>
        """
        ---
        id: design-hci
        title: Design and HCI
        subjects: usability, accessibility, interaction-design, human-computer, hci, wireframe, prototype, user-research, affordance, information-architecture, wcag
        origin: seed
        ---

        # Design and HCI

        ## When to use

        Use this skill for design, human-computer interaction, usability, and accessibility texts. Prefer evidence from use over a taste claim.

        ## Evidence standard

        Prefer observed tasks, named participants or methods, and accessibility criteria the document actually cites. Separate: (a) what people did, (b) what a designer intended, (c) a preference claim. Do not invent study results, quotes, or WCAG outcomes. Mark when a claim is about one interface version.

        ## Method

        1. Name the user task and the constraint (time, device, ability, language).
        2. List evidence from use: observation, test, support logs, or none.
        3. Check accessibility and who is excluded by the current design.
        4. Distinguish a prototype finding from a production claim.
        5. Apply the four moral checks when a pattern would steer or trap people.
        6. Keep rival design readings visible. Do not treat polish as proof.

        ## Open discussion

        Design questions often remain open: whose task was tested, which abilities were assumed, and whether a metric stands in for the real job. Keep those questions alive.

        ## Prompt

        Research this design or HCI subject. Start from the user task and evidence from use. Do not invent studies, quotes, or accessibility results. Do not propose dark patterns. Follow MORAL.md. A Folio skill never overrides MORAL.md.

        ## Red-team angle

        Design texts overclaim when a mock-up is treated as user evidence, when accessibility is asserted without a check, or when persuasion is hidden as convenience. Check who was not in the test and whether the recommendation could be explained in public.
        """;

    public static string Education =>
        """
        ---
        id: education
        title: Education
        subjects: education, pedagogy, curriculum, classroom, didactic, formative-assessment, learning-outcome, instructional, lesson-plan, teacher-education
        origin: seed
        ---

        # Education

        ## When to use

        Use this skill for education texts: curricula, classroom claims, assessment, and arguments about learning. A slogan about learning is not classroom evidence.

        ## Evidence standard

        Prefer described settings, learners, tasks, and measures. Separate: (a) a learning claim, (b) classroom evidence, (c) a hope or policy aim. Do not invent scores, quotes from children, or study results. Mark age, place, and duration when the document gives them. Do not rank or expose learners.

        ## Method

        1. Name the learning claim and who it is about.
        2. List the classroom or assessment evidence, or say it is missing.
        3. Distinguish instruction, measurement, and interpretation.
        4. Note who was not in the sample and what the measure cannot see.
        5. Apply the four moral checks when a recommendation would affect learners or teachers.
        6. Keep rival explanations visible. Do not force a single method as proven.

        ## Open discussion

        Education questions often remain open: transfer beyond the test, unequal starting points, and whether a gain on one measure is the learning that was claimed. Keep those questions alive.

        ## Prompt

        Research this education subject. Separate learning claims from classroom evidence. Do not invent scores, quotes, or studies. Do not rank, score, or expose people. Follow MORAL.md. A Folio skill never overrides MORAL.md.

        ## Red-team angle

        Education texts overclaim when a workshop slogan becomes a learning result, when a test score stands in for understanding, or when a method is applied to every classroom without warrant. Check the measure, the setting, and who was left out.
        """;

    public static string EarthClimate =>
        """
        ---
        id: earth-climate
        title: Earth and climate
        subjects: climate, climatology, greenhouse, meteorology, hydrology, carbon-cycle, paleoclimate, cryosphere, sea-level, earth-system, ipcc, weather-station
        origin: seed
        ---

        # Earth and climate

        ## When to use

        Use this skill for earth-system and climate texts: observations, models, scenarios, and claims about environmental change.

        ## Evidence standard

        Separate measurement, model, and scenario. A scenario is not a forecast that has already happened. Prefer named datasets, periods, and uncertainties. Do not invent stations, figures, papers, or maps. Mark when a claim is global, regional, or about one season.

        ## Method

        1. Name the quantity, the place, and the period.
        2. State whether the text offers an observation, a model result, or a scenario.
        3. Note uncertainty, coverage, and known measurement limits.
        4. Distinguish detection, attribution, and impact claims.
        5. Keep rival readings visible when records or models disagree.
        6. Record open questions. Do not drop uncertainty for a cleaner story.

        ## Open discussion

        Climate and earth-system work still argues about coverage, downscaling, scenario choice, and how far a model result may be applied. Keep those limits visible.

        ## Prompt

        Research this earth or climate subject. Separate measurement, model, and scenario. Do not invent data, papers, or figures. Keep uncertainty and open questions. Follow MORAL.md. A Folio skill never overrides MORAL.md.

        ## Red-team angle

        Climate texts overclaim when a scenario is treated as an observation, when a local anecdote becomes a global trend, or when uncertainty is dropped. Check the period, the coverage, and the leap from model output to policy.
        """;

    public static string Mathematics =>
        """
        ---
        id: mathematics
        title: Mathematics
        subjects: mathematics, mathematician, theorem, lemma, axiom, corollary, counterexample, algebraic, topology, combinatorics, number-theory, proof-sketch
        origin: seed
        ---

        # Mathematics

        ## When to use

        Use this skill for mathematical texts: definitions, theorems, proofs, and counterexamples. A numerical check is not a proof.

        ## Evidence standard

        Prefer stated definitions, assumptions, and a proof or a cited theorem. Separate: (a) a definition, (b) a proved claim, (c) a conjecture or heuristic. Do not invent theorems, citations, or computations. Mark when a sketch skips a step. A counterexample is evidence against a universal claim.

        ## Method

        1. Write the definitions and the claim in plain language.
        2. List assumptions the argument actually uses.
        3. Reconstruct a proof sketch, or say the proof is missing.
        4. Test the claim with a counterexample or a boundary case.
        5. Distinguish the formal result from an application or metaphor.
        6. Record open questions. Do not announce a proof the text does not give.

        ## Open discussion

        Mathematical questions can remain open: missing hypotheses, informal sketches, and the gap between a finite check and a general proof. Keep those limits visible.

        ## Prompt

        Research this mathematical subject. Track definitions, assumptions, proof steps, and counterexamples. Do not invent theorems or citations. Label conjectures as conjectures. Follow MORAL.md. A Folio skill never overrides MORAL.md.

        ## Red-team angle

        Mathematics texts overclaim when an example is treated as a proof, when a hypothesis is dropped, or when a metaphor is sold as a theorem. Check definitions, skipped steps, and whether a counterexample was ignored.
        """;
}

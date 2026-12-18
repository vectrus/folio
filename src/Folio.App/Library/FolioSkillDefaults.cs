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

    public static IReadOnlyList<string> SeedIds { get; } =
    [
        GeneralFactsId,
        PhilosophyId,
        PsychologyId,
        NeuroscienceId,
    ];

    public static IReadOnlyList<FolioSkill> AllSeeds =>
    [
        ParseSeed(GeneralFacts),
        ParseSeed(Philosophy),
        ParseSeed(Psychology),
        ParseSeed(Neuroscience),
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
}

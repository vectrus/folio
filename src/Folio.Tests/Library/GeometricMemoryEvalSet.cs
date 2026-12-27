namespace Folio.Tests.Library;

/// <summary>
/// Hand-written retrieval set for geometric memory. Documents and queries are
/// original text, not copied from a user library.
/// </summary>
internal static class GeometricMemoryEvalSet
{
    public static IReadOnlyList<EvalDocument> Documents { get; } =
    [
        new("lfp-en", "LFP battery chemistry", "en", "energy",
            """
            # Lithium iron phosphate

            LFP battery cells prefer thermal stability and long cycle life.
            Lithium iron phosphate trades some energy density for safer cathode chemistry.
            Pack designers watch cell temperature, charge rate, and cycle fade.
            """),
        new("pack-en", "LFP pack notes", "en", "energy",
            """
            # Pack design

            Lithium iron phosphate cells need a battery management system that balances voltage.
            Thermal stability of LFP packs matters more than peak energy density.
            Cycle life stays high when charge current stays moderate.
            """),
        new("sourdough-en", "Sourdough starter", "en", "cooking",
            """
            # Bread

            Feed the sourdough starter with flour and water until the loaf rises.
            A ripe starter smells tangy and doubles after feeding.
            Bake the loaf when the crumb is open and the crust is dark.
            """),
        new("warmtepomp-nl", "Warmtepomp in huis", "nl", "energy",
            """
            # Warmtepomp

            Een warmtepomp haalt warmte uit de buitenlucht of uit de bodem.
            Het rendement hangt af van de aanvoertemperatuur en van goede isolatie.
            Bij vorst daalt de COP, daarom blijft een elektrische bijverwarming soms nodig.
            """),
        new("isolatie-nl", "Isolatie en warmtepomp", "nl", "energy",
            """
            # Isolatie

            Goede isolatie verlaagt het energieverbruik van een warmtepomp.
            Spouwmuurisolatie en dakisolatie houden de aanvoertemperatuur laag.
            Zonder isolatie moet de warmtepomp harder werken en daalt het rendement.
            """),
        new("stamppot-nl", "Stamppot koken", "nl", "cooking",
            """
            # Stamppot

            Stamppot van aardappelen, boerenkool en rookworst is een wintergerecht.
            Kook de aardappelen gaar, stamp ze grof en meng de boerenkool erdoor.
            Serveer met rookworst en een klont boter.
            """),
        new("erwtensoep-nl", "Erwtensoep", "nl", "cooking",
            """
            # Erwtensoep

            Erwtensoep vraagt spliterwten, prei, selderij en rookworst.
            Laat de soep lang trekken tot de erwten uit elkaar vallen.
            De soep is dik genoeg als een lepel er rechtop in blijft staan.
            """),
        new("roman-roads-en", "Roman roads", "en", "history",
            """
            # Roman roads

            Roman roads used layered stone, gravel, and a cambered surface so rain ran off.
            Surveyors kept long straight stretches between towns and forts.
            Milestones recorded distances for the army and for traders.
            """),
        new("roman-forts-en", "Roman forts", "en", "history",
            """
            # Roman forts

            A Roman fort housed soldiers who guarded the roads and the frontier.
            Barracks, granaries, and a headquarters building stood inside the rampart.
            Forts sat a day's march apart along many military roads.
            """),
        new("exoplanets-en", "Exoplanet transits", "en", "astronomy",
            """
            # Transit photometry

            Transit photometry detects exoplanets when a planet dims its star.
            The dip depth estimates the planet radius relative to the star.
            Repeated transits fix the orbital period.
            """),
        new("spectroscopy-en", "Exoplanet atmospheres", "en", "astronomy",
            """
            # Transmission spectroscopy

            Transmission spectroscopy reads an exoplanet atmosphere during transit.
            Starlight filtered through the limb leaves molecular fingerprints.
            Water, sodium, and carbon dioxide can appear in the spectrum.
            """),
        new("vaccine-en", "mRNA vaccines", "en", "medicine",
            """
            # mRNA vaccines

            mRNA vaccines teach cells to display a viral protein without using live virus.
            Lipid nanoparticles carry the messenger RNA into cells.
            The immune system then builds antibodies and T-cell memory.
            """),
        new("immunity-en", "Vaccine immunity", "en", "medicine",
            """
            # Adaptive immunity

            Adaptive immunity remembers antigens after vaccination or infection.
            Memory B cells can raise antibodies quickly on a later exposure.
            Boosters refresh that memory when antibody levels fall.
            """),
        new("async-en", "C# async await", "en", "software",
            """
            # Asynchronous C#

            async and await in C# schedule work without blocking a thread.
            An async method returns a Task that completes later.
            ConfigureAwait matters when a captured synchronization context would deadlock.
            """),
        new("tasks-en", "C# tasks", "en", "software",
            """
            # Task continuations

            Task continuations compose asynchronous C# operations.
            WhenAll waits for several tasks; WhenAny returns the first finished task.
            Cancellation tokens stop cooperative asynchronous work.
            """),
        new("dijken-nl", "Dijken en waterkering", "nl", "water",
            """
            # Dijken

            Dijken keren het water van de zee en van de rivieren.
            Een dijk moet hoog genoeg zijn voor stormvloed en hoogwater.
            Waterschappen inspecteren de bekleding, de kruin en de teen van de dijk.
            """),
        new("polders-nl", "Polders en gemalen", "nl", "water",
            """
            # Polders

            Een polder ligt achter de dijk en wordt droog gehouden door gemalen.
            Het gemaal pompt overtollig water uit de polder naar de boezem.
            Zonder bemaling zou de polder vollopen met kwel en regenwater.
            """),
        new("compost-en", "Compost heap", "en", "garden",
            """
            # Compost

            Compost needs carbon, nitrogen, moisture, and air.
            Turn the heap so the centre stays aerobic and hot.
            Finished compost is dark, crumbly, and earthy.
            """),
        new("soil-en", "Garden soil", "en", "garden",
            """
            # Garden soil

            Garden soil improves when compost adds organic matter.
            Worms and microbes break residues into nutrients plants can use.
            Mulch keeps soil moisture even and feeds the compost cycle.
            """),
        new("inflation-en", "Inflation", "en", "economics",
            """
            # Inflation

            Inflation is a sustained rise in the general price level.
            Demand shocks and supply shocks can both push prices up.
            Real wages fall when wages lag behind consumer prices.
            """),
        new("rates-en", "Interest rates", "en", "economics",
            """
            # Interest rates

            Central banks raise interest rates to slow inflation.
            Higher rates cool borrowing, investment, and spending.
            Rate cuts support demand when inflation is already falling.
            """),
        new("cycling-en", "Racing bicycle", "en", "sport",
            """
            # Racing bicycle

            A racing bicycle uses narrow tires, drop handlebars, and light wheels.
            Tire pressure and rolling resistance change speed on smooth roads.
            Riders draft behind others to save energy in a pack.
            """),
        new("photo-a-en", "Photosynthesis notes", "en", "biology",
            """
            # Photosynthesis

            Photosynthesis converts sunlight, water, and carbon dioxide into sugars.
            Chlorophyll in chloroplasts captures light energy.
            Oxygen is released as a by-product of splitting water.
            """),
        new("photo-b-en", "Photosynthesis summary", "en", "biology",
            """
            # Photosynthesis

            Photosynthesis converts sunlight, water and carbon dioxide into sugars.
            Chlorophyll in the chloroplasts captures light energy for the plant.
            Oxygen leaves the leaf as a by-product of splitting water.
            """),
        new("long-book-en", "The Delft Chronicle", "en", "archive",
            LongChronicle()),
        new("poetry-nl", "Avond op de gracht", "nl", "poetry",
            """
            # Avond

            De avond valt over de gracht en een merel zingt in de kastanje.
            Lantaarns spiegelen in het water, fietsen tikken over de brug.
            Niemand heeft haast, de stad ademt langzaam uit.
            """),
        new("cafe-nl", "Café in Utrecht", "nl", "travel",
            """
            # Café

            Het café in Utrecht serveert koffie en naïve tekeningen aan de muur.
            Bezoekers bestellen een espresso of een thee met citroen.
            De ober schrijft de rekening met een potlood.
            """),
        new("shop-a-nl", "Webwinkel productpagina", "nl", "shop",
            """
            # Product

            Winkelwagen. Voeg toe aan winkelwagen. Bestellen. Verzending.
            Klantenservice. Account. Inloggen. Filter. Sorteer op prijs.
            Gerelateerde producten. Toevoegen. Afrekenen. Bezorging.
            """),
        new("shop-b-nl", "Andere webwinkelpagina", "nl", "shop",
            """
            # Aanbieding

            Winkelwagen. Product toevoegen. Afrekenen. Bezorging.
            Klantenservice. Account. Inloggen. Filter resultaten.
            Voeg toe. Bestellen. Verzending. Retourneren.
            """),
        new("mixed-heat-nl-en", "Heat pumps and warmtepompen", "mixed", "energy",
            """
            # Heat pumps

            Warmtepompen and heat pumps both move heat instead of burning fuel.
            COP is higher when the temperature lift stays small.
            A well insulated house lets the heat pump run at a lower supply temperature.
            """),
        new("fiets-nl", "Fietsen in de regen", "nl", "transport",
            """
            # Fietsen

            Het is niet zo dat een fiets in de regen prettig is, maar je kunt het wel.
            Als het hard waait, dan is een jas nodig. Dat geldt ook voor de tas.
            Een lekke band is vervelend, maar dat hoort bij het fietsen in de stad.
            """),
        new("belasting-nl", "Belastingaangifte", "nl", "tax",
            """
            # Aangifte

            Het is niet zo dat een aangifte vanzelf gaat. Als je het formulier opent,
            dan moet je de cijfers invullen. Dat is nodig voor de belasting, ook als
            het lastig is. Een brief van de dienst is niet hetzelfde als een aanslag.
            """),
    ];

    public static IReadOnlyList<EvalQuery> Queries { get; } =
    [
        new("lithium iron phosphate thermal stability", ["lfp-en", "pack-en"], "en", "energy"),
        new("feed sourdough starter flour water loaf", ["sourdough-en"], "en", "cooking"),
        new("warmtepomp isolatie aanvoertemperatuur rendement", ["warmtepomp-nl", "isolatie-nl", "mixed-heat-nl-en"], "nl", "energy"),
        new("stamppot boerenkool rookworst aardappelen", ["stamppot-nl"], "nl", "cooking"),
        new("Roman roads layered stone milestones", ["roman-roads-en", "roman-forts-en"], "en", "history"),
        new("exoplanet transit photometry radius period", ["exoplanets-en", "spectroscopy-en"], "en", "astronomy"),
        new("mRNA vaccine antibodies T-cell memory", ["vaccine-en", "immunity-en"], "en", "medicine"),
        new("C# async await Task cancellation", ["async-en", "tasks-en"], "en", "software"),
        new("dijken polders gemalen stormvloed", ["dijken-nl", "polders-nl"], "nl", "water"),
        new("compost garden soil organic matter", ["compost-en", "soil-en"], "en", "garden"),
        new("inflation interest rates central banks", ["inflation-en", "rates-en"], "en", "economics"),
        new("racing bicycle narrow tires drafting", ["cycling-en"], "en", "sport"),
        new("photosynthesis sunlight carbon dioxide chlorophyll", ["photo-a-en", "photo-b-en"], "en", "biology"),
        new("Where is the vault key stored in Delft?", ["long-book-en"], "en", "archive"),
        new("merel zingt gracht avond kastanje", ["poetry-nl"], "nl", "poetry"),
        new("café Utrecht koffie espresso", ["cafe-nl"], "nl", "travel"),
        new("erwtensoep spliterwten prei", ["erwtensoep-nl"], "nl", "cooking"),
        new("Roman fort barracks granaries rampart", ["roman-forts-en", "roman-roads-en"], "en", "history"),
        new("heat pump COP temperature lift insulation", ["mixed-heat-nl-en", "warmtepomp-nl", "isolatie-nl"], "en", "energy"),
        new("waterkering dijk zee hoogwater waterschap", ["dijken-nl"], "nl", "water"),
        new("transmission spectroscopy exoplanet atmosphere water", ["spectroscopy-en", "exoplanets-en"], "en", "astronomy"),
        new("stamppot wintergerecht, niet de warmtepomp", ["stamppot-nl"], "nl", "cooking"),
        new("bike pack rolling resistance handlebars", ["cycling-en"], "en", "sport"),
        new("booster shots memory B cells vaccination", ["immunity-en", "vaccine-en"], "en", "medicine"),
        new("polder bemaling kwel regenwater gemaal", ["polders-nl", "dijken-nl"], "nl", "water"),
        new("hidden inventory observatory stairs vault key", ["long-book-en"], "en", "archive"),
        new("fiets regen lekke band bagagedrager", ["fiets-nl"], "nl", "transport"),
        new("belastingaangifte formulier aanslag", ["belasting-nl"], "nl", "tax"),
        new(
            "planning notes about dinner",
            ["long-book-en"],
            "en",
            "archive",
            MentionText: "Please open The Delft Chronicle and find the vault key."),
    ];

    internal const string DeepFact = "The vault key is stored under the Delft observatory stairs.";

    private static string LongChronicle()
    {
        var preface = new System.Text.StringBuilder();
        preface.AppendLine("# The Delft Chronicle");
        preface.AppendLine();
        preface.AppendLine("Title page. Printed for the city archive. All rights reserved.");
        preface.AppendLine("Preface. This chronicle gathers weather notes, canal tolls, and market prices.");
        for (int i = 0; i < 40; i++)
        {
            preface.AppendLine(
                $"Chapter {i + 1}. Clerks copied grain prices, wind direction, and the names of night watchmen.");
        }

        preface.AppendLine();
        preface.AppendLine("## Hidden inventory");
        preface.AppendLine();
        preface.AppendLine(DeepFact);
        preface.AppendLine("The observatory stairs remain closed to the public after dusk.");
        return preface.ToString();
    }
}

internal sealed record EvalDocument(
    string Id,
    string Title,
    string Language,
    string Subject,
    string Markdown);

internal sealed record EvalQuery(
    string Text,
    string[] ExpectedIds,
    string Language,
    string Subject,
    string? MentionText = null);

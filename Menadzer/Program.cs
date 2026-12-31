using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using Zajednicko;

namespace Menadzer
{
    class Program
    {
        const string SERVER_IP = "127.0.0.1";
        const int UDP_PORT = 51000;
        const int BUFFER_SIZE = 8192;
        const int UDP_CEKANJE = 5000; // milisekunde

        static string korisnickoIme;
        static IPEndPoint serverUdpAdresa = new IPEndPoint(IPAddress.Parse(SERVER_IP), UDP_PORT);
        static Socket udpUticnica;
        static Socket tcpUticnica;

        static void Main(string[] args)
        {
            korisnickoIme = UcitajKorisnickoIme(args);
            Console.WriteLine("Menadzer: {0}", korisnickoIme);

            udpUticnica = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            // UDP je nepouzdan, pa se na odgovor ne ceka beskonacno
            udpUticnica.ReceiveTimeout = UDP_CEKANJE;
            tcpUticnica = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

            try
            {
                if (PrijaviSe())
                    PrikaziMeni();
            }
            catch (SocketException ex)
            {
                Console.WriteLine("Greska u komunikaciji sa serverom: {0}", ex.Message);
            }

            if (tcpUticnica.Connected)
                tcpUticnica.Shutdown(SocketShutdown.Both);
            tcpUticnica.Close();
            udpUticnica.Close();

            Console.WriteLine("Pritisnite Enter za izlaz.");
            Console.ReadLine();
        }

        // Ime se unosi samo pri prvom pokretanju. Argument bira fajl, za vise menadzera na istom racunaru.
        static string UcitajKorisnickoIme(string[] args)
        {
            string broj = args.Length > 0 ? args[0] : "";
            string putanja = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "korisnik" + broj + ".txt");

            if (File.Exists(putanja))
            {
                string sacuvano = File.ReadAllText(putanja).Trim();
                if (sacuvano != "")
                    return sacuvano;
            }

            string ime = UnesiTekst("Unesite korisnicko ime: ");
            File.WriteAllText(putanja, ime);
            return ime;
        }

        // UDP prijava, zatim TCP veza sa adresom koju je server poslao
        static bool PrijaviSe()
        {
            string prijava = "MENADZER:" + korisnickoIme;

            byte[] bafer = new byte[BUFFER_SIZE];
            int brojBajtova = PosaljiUdp(prijava, bafer);
            string odgovor = Encoding.UTF8.GetString(bafer, 0, brojBajtova);
            if (odgovor.StartsWith("GRESKA"))
            {
                Console.WriteLine(odgovor);
                return false;
            }
            Console.WriteLine("TCP uticnica servera: {0}", odgovor);

            string[] delovi = odgovor.Split(':');
            tcpUticnica.Connect(new IPEndPoint(IPAddress.Parse(delovi[0]), int.Parse(delovi[1])));

            // Ista poruka preko TCP-a, da bi server znao cija je veza
            Console.WriteLine("Cekam potvrdu servera...");
            odgovor = PosaljiTcp(Encoding.UTF8.GetBytes(prijava));
            Console.WriteLine("Odgovor servera: {0}", odgovor);
            return odgovor == "OK";
        }

        static void PrikaziMeni()
        {
            while (true)
            {
                Console.WriteLine();
                Console.WriteLine("1. Dodaj zadatak");
                Console.WriteLine("2. Pregled zadataka");
                Console.WriteLine("3. Povecaj prioritet zadatka");
                Console.WriteLine("0. Kraj");
                Console.Write("Izbor: ");
                string izbor = Console.ReadLine();

                if (izbor == "1")
                    DodajZadatak();
                else if (izbor == "2")
                    PregledZadataka();
                else if (izbor == "3")
                    PovecajPrioritet();
                else if (izbor == "0" || izbor == null)
                    return;
                else
                    Console.WriteLine("Nepostojeca opcija.");
            }
        }

        static void DodajZadatak()
        {
            ZadatakProjekta zadatak = new ZadatakProjekta();
            zadatak.Naziv = UnesiTekst("Naziv: ");
            zadatak.Zaposleni = UnesiTekst("Zaposleni (korisnicko ime): ");
            zadatak.Rok = UnesiDatum("Rok (dd.MM.gggg): ");
            zadatak.Prioritet = UnesiBroj("Prioritet (manji broj je veci prioritet): ");
            zadatak.Status = StatusZadatka.NaCekanju;

            Console.WriteLine("Odgovor servera: {0}", PosaljiTcp(Serijalizuj(zadatak)));
        }

        static void PregledZadataka()
        {
            List<ZadatakProjekta> zadaci = PreuzmiZadatke();
            if (zadaci == null)
                return;

            // Server salje i zavrsene zadatke koji imaju komentar, oni se ispisuju posebno
            List<ZadatakProjekta> aktivni = new List<ZadatakProjekta>();
            List<ZadatakProjekta> zavrseni = new List<ZadatakProjekta>();
            foreach (ZadatakProjekta zadatak in zadaci)
            {
                if (zadatak.Status == StatusZadatka.Zavrsen)
                    zavrseni.Add(zadatak);
                else
                    aktivni.Add(zadatak);
            }

            if (aktivni.Count == 0)
                Console.WriteLine("Nema zadataka na cekanju ili u toku.");
            else
                IspisiZadatke(aktivni);

            if (zavrseni.Count > 0)
                IspisiKomentare(zavrseni);
        }

        static void IspisiKomentare(List<ZadatakProjekta> zadaci)
        {
            Console.WriteLine();
            Console.WriteLine("Zavrseni zadaci sa komentarom:");
            Console.WriteLine("{0,-25}{1,-15}{2}", "Naziv", "Zaposleni", "Komentar");
            foreach (ZadatakProjekta zadatak in zadaci)
                Console.WriteLine("{0,-25}{1,-15}{2}", zadatak.Naziv, zadatak.Zaposleni, zadatak.Komentar);
        }

        // Prioritet se povecava zadacima na cekanju kojima je ostao dan ili dva do roka
        static void PovecajPrioritet()
        {
            List<ZadatakProjekta> zadaci = PreuzmiZadatke();
            if (zadaci == null)
                return;

            List<ZadatakProjekta> hitni = new List<ZadatakProjekta>();
            foreach (ZadatakProjekta zadatak in zadaci)
            {
                if (zadatak.Status == StatusZadatka.NaCekanju && zadatak.BlizuRoka())
                    hitni.Add(zadatak);
            }

            if (hitni.Count == 0)
            {
                Console.WriteLine("Nema zadataka na cekanju kojima je ostao dan ili dva do roka.");
                return;
            }

            IspisiZadatke(hitni);
            string naziv = UnesiTekst("Naziv zadatka: ");
            int prioritet = UnesiBroj("Novi prioritet (manji broj od trenutnog): ");

            string poruka = naziv + ":" + prioritet;
            Console.WriteLine("Odgovor servera: {0}", PosaljiTcp(Encoding.UTF8.GetBytes(poruka)));
        }

        static void IspisiZadatke(List<ZadatakProjekta> zadaci)
        {
            Console.WriteLine("{0,-25}{1,-15}{2,-12}{3,-13}{4,-10}", "Naziv", "Zaposleni", "Status", "Rok", "Prioritet");
            foreach (ZadatakProjekta zadatak in zadaci)
            {
                string napomena = "";
                if (zadatak.BlizuRoka())
                {
                    // Posebno se naglasavaju zadaci kojima uskoro istice rok
                    Console.ForegroundColor = ConsoleColor.Red;
                    napomena = "!!! ROK USKORO ISTICE";
                }

                Console.WriteLine("{0,-25}{1,-15}{2,-12}{3,-13}{4,-10}{5}", zadatak.Naziv, zadatak.Zaposleni,
                    zadatak.NazivStatusa(), zadatak.Rok.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                    zadatak.Prioritet, napomena);
                Console.ResetColor();
            }
        }

        // --------------------------- Mreza ---------------------------

        // Vraca null ako odgovor nije stigao, a program moze da nastavi rad
        static List<ZadatakProjekta> PreuzmiZadatke()
        {
            try
            {
                byte[] bafer = new byte[BUFFER_SIZE];
                int brojBajtova = PosaljiUdp("ZADACI:" + korisnickoIme, bafer);
                using (MemoryStream ms = new MemoryStream(bafer, 0, brojBajtova))
                {
                    BinaryFormatter bf = new BinaryFormatter();
                    return (List<ZadatakProjekta>)bf.Deserialize(ms);
                }
            }
            catch (SocketException ex)
            {
                Console.WriteLine("Zadaci nisu preuzeti: {0}", ex.Message);
                return null;
            }
        }

        // Salje datagram i ceka odgovor, vraca broj primljenih bajtova
        static int PosaljiUdp(string poruka, byte[] bafer)
        {
            byte[] podaci = Encoding.UTF8.GetBytes(poruka);
            udpUticnica.SendTo(podaci, 0, podaci.Length, SocketFlags.None, serverUdpAdresa);

            EndPoint posiljalac = new IPEndPoint(IPAddress.Any, 0);
            return udpUticnica.ReceiveFrom(bafer, ref posiljalac);
        }

        // Salje poruku preko TCP veze i ceka tekstualni odgovor
        static string PosaljiTcp(byte[] podaci)
        {
            tcpUticnica.Send(podaci);

            byte[] bafer = new byte[BUFFER_SIZE];
            int brojBajtova = tcpUticnica.Receive(bafer);
            if (brojBajtova == 0)
                // Server je zatvorio vezu, obradjuje se u Main kao i ostale greske
                throw new SocketException((int)SocketError.ConnectionReset);

            return Encoding.UTF8.GetString(bafer, 0, brojBajtova);
        }

        static byte[] Serijalizuj(object objekat)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                BinaryFormatter bf = new BinaryFormatter();
                bf.Serialize(ms, objekat);
                return ms.ToArray();
            }
        }

        // --------------------------- Unos ---------------------------

        static string UnesiTekst(string opis)
        {
            while (true)
            {
                Console.Write(opis);
                string tekst = (Console.ReadLine() ?? "").Trim();
                // Dvotacka razdvaja delove poruke, pa ne sme da bude u tekstu
                if (tekst != "" && !tekst.Contains(":"))
                    return tekst;
                Console.WriteLine("Unos ne sme da bude prazan niti da sadrzi dvotacku.");
            }
        }

        static int UnesiBroj(string opis)
        {
            while (true)
            {
                Console.Write(opis);
                int broj;
                if (int.TryParse(Console.ReadLine(), out broj) && broj >= 1)
                    return broj;
                Console.WriteLine("Unesite ceo broj veci od nule.");
            }
        }

        static DateTime UnesiDatum(string opis)
        {
            while (true)
            {
                Console.Write(opis);
                DateTime datum;
                if (DateTime.TryParseExact(Console.ReadLine(), "d.M.yyyy", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out datum) && datum >= DateTime.Today)
                    return datum;
                Console.WriteLine("Unesite ispravan datum koji nije prosao, na primer 15.01.2027");
            }
        }
    }
}

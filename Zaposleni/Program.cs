using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using Zajednicko;

namespace Zaposleni
{
    class Program
    {
        const string SERVER_IP = "127.0.0.1";
        const int UDP_PORT = 51000;
        const int BUFFER_SIZE = 8192;
        const int UDP_CEKANJE = 5000; // milisekunde

        static string korisnickoIme;
        static Socket udpUticnica;
        static Socket tcpUticnica;

        static void Main(string[] args)
        {
            korisnickoIme = UcitajKorisnickoIme(args);
            Console.WriteLine("Zaposleni: {0}", korisnickoIme);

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

        // Ime se unosi samo pri prvom pokretanju. Argument bira fajl, za vise zaposlenih na istom racunaru.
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
            IPEndPoint serverUdpAdresa = new IPEndPoint(IPAddress.Parse(SERVER_IP), UDP_PORT);
            byte[] prijava = Encoding.UTF8.GetBytes("ZAPOSLENI:" + korisnickoIme);
            udpUticnica.SendTo(prijava, 0, prijava.Length, SocketFlags.None, serverUdpAdresa);

            byte[] bafer = new byte[BUFFER_SIZE];
            EndPoint posiljalac = new IPEndPoint(IPAddress.Any, 0);
            int brojBajtova = udpUticnica.ReceiveFrom(bafer, ref posiljalac);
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
            odgovor = PosaljiTekst("ZAPOSLENI:" + korisnickoIme);
            Console.WriteLine("Odgovor servera: {0}", odgovor);
            return odgovor == "OK";
        }

        static void PrikaziMeni()
        {
            while (true)
            {
                Console.WriteLine();
                Console.WriteLine("1. Lista zadataka");
                Console.WriteLine("2. Preuzmi zadatak");
                Console.WriteLine("3. Zavrsi zadatak");
                Console.WriteLine("0. Kraj");
                Console.Write("Izbor: ");
                string izbor = Console.ReadLine();

                if (izbor == "1")
                    IspisiZadatke();
                else if (izbor == "2")
                    Console.WriteLine("Odgovor servera: {0}", PosaljiTekst(UnesiTekst("Naziv zadatka: ")));
                else if (izbor == "3")
                    ZavrsiZadatak();
                else if (izbor == "0" || izbor == null)
                    return;
                else
                    Console.WriteLine("Nepostojeca opcija.");
            }
        }

        static void ZavrsiZadatak()
        {
            string poruka = UnesiTekst("Naziv zadatka: ") + ":Zavrsen";
            Console.Write("Komentar (Enter ako ga nema): ");
            string komentar = (Console.ReadLine() ?? "").Trim();
            // Komentar je opcion i dodaje se na postojecu poruku
            if (komentar != "")
                poruka += ":" + komentar;

            Console.WriteLine("Odgovor servera: {0}", PosaljiTekst(poruka));
        }

        // Server salje listu vec sortiranu po prioritetu
        static void IspisiZadatke()
        {
            byte[] bafer = new byte[BUFFER_SIZE];
            int brojBajtova = PosaljiTcp("LISTA", bafer);

            List<ZadatakProjekta> zadaci;
            using (MemoryStream ms = new MemoryStream(bafer, 0, brojBajtova))
            {
                BinaryFormatter bf = new BinaryFormatter();
                zadaci = (List<ZadatakProjekta>)bf.Deserialize(ms);
            }

            if (zadaci.Count == 0)
            {
                Console.WriteLine("Nema dodeljenih zadataka.");
                return;
            }

            Console.WriteLine("{0,-25}{1,-12}{2,-13}{3,-10}", "Naziv", "Status", "Rok", "Prioritet");
            foreach (ZadatakProjekta zadatak in zadaci)
            {
                Console.WriteLine("{0,-25}{1,-12}{2,-13}{3,-10}", zadatak.Naziv, zadatak.NazivStatusa(),
                    zadatak.Rok.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), zadatak.Prioritet);
            }
        }

        // Salje poruku preko TCP veze i ceka odgovor, vraca broj primljenih bajtova
        static int PosaljiTcp(string poruka, byte[] bafer)
        {
            tcpUticnica.Send(Encoding.UTF8.GetBytes(poruka));

            int brojBajtova = tcpUticnica.Receive(bafer);
            if (brojBajtova == 0)
                // Server je zatvorio vezu, obradjuje se u Main kao i ostale greske
                throw new SocketException((int)SocketError.ConnectionReset);
            return brojBajtova;
        }

        // Za poruke na koje server odgovara tekstom
        static string PosaljiTekst(string poruka)
        {
            byte[] bafer = new byte[BUFFER_SIZE];
            int brojBajtova = PosaljiTcp(poruka, bafer);
            return Encoding.UTF8.GetString(bafer, 0, brojBajtova);
        }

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
    }
}

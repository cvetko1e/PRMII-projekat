using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using System.Threading;
using Zajednicko;

namespace Server
{
    class Program
    {
        const string SERVER_IP = "127.0.0.1";
        const int UDP_PORT = 51000;
        const int TCP_PORT = 51001;
        const int BUFFER_SIZE = 8192;

        // Kljuc je korisnicko ime menadzera, a vrednost lista njegovih zadataka
        static Dictionary<string, List<ZadatakProjekta>> zadaci = new Dictionary<string, List<ZadatakProjekta>>();

        static Socket udpUticnica;
        static Socket tcpUticnica;

        // Svi klijenti koji su trenutno povezani preko TCP-a
        static List<Klijent> klijenti = new List<Klijent>();

        static void Main(string[] args)
        {
            try
            {
                // UDP uticnica za prijavu i pregled zadataka
                udpUticnica = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                udpUticnica.Bind(new IPEndPoint(IPAddress.Any, UDP_PORT));

                // TCP uticnica za uspostavu veze sa klijentima
                tcpUticnica = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                tcpUticnica.Bind(new IPEndPoint(IPAddress.Any, TCP_PORT));
                tcpUticnica.Listen(10);

                // Neblokirajuci rezim, da nijedan poziv ne zaustavi petlju
                udpUticnica.Blocking = false;
                tcpUticnica.Blocking = false;
            }
            catch (SocketException ex)
            {
                Console.WriteLine("Server nije pokrenut: {0}", ex.Message);
                Console.ReadKey();
                return;
            }

            Console.WriteLine("Server je pokrenut. UDP port: {0}, TCP port: {1}", UDP_PORT, TCP_PORT);
            Console.WriteLine("Za kraj rada pritisnite Esc.");

            bool kraj = false;
            while (!kraj)
            {
                // Polling: u svakom prolazu se svaka uticnica pita da li je nesto stiglo
                if (udpUticnica.Poll(0, SelectMode.SelectRead))
                    ObradiUdpPoruku();

                if (tcpUticnica.Poll(0, SelectMode.SelectRead))
                    PrihvatiKlijenta();

                // Unazad, da uklanjanje klijenta iz liste ne preskoci sledeceg
                for (int i = klijenti.Count - 1; i >= 0; i--)
                {
                    if (klijenti[i].Uticnica.Poll(0, SelectMode.SelectRead))
                        ObradiTcpPoruku(klijenti[i]);
                }

                if (Console.KeyAvailable && Console.ReadKey(true).Key == ConsoleKey.Escape)
                    kraj = true;

                // Pauza da petlja ne trosi procesor
                Thread.Sleep(100);
            }

            for (int i = klijenti.Count - 1; i >= 0; i--)
                PrekiniVezu(klijenti[i]);
            tcpUticnica.Close();
            udpUticnica.Close();
        }

        // ----------------------------- UDP -----------------------------

        static void ObradiUdpPoruku()
        {
            byte[] bafer = new byte[BUFFER_SIZE];
            EndPoint posiljalac = new IPEndPoint(IPAddress.Any, 0);

            try
            {
                int brojBajtova = udpUticnica.ReceiveFrom(bafer, ref posiljalac);
                string poruka = Encoding.UTF8.GetString(bafer, 0, brojBajtova);
                Console.WriteLine("UDP {0}: {1}", posiljalac, poruka);

                byte[] odgovor;
                if (poruka.StartsWith("ZADACI:"))
                    odgovor = Serijalizuj(ZadaciZaPregled(poruka.Substring("ZADACI:".Length)));
                else
                    odgovor = Encoding.UTF8.GetBytes(Prijavi(poruka));

                udpUticnica.SendTo(odgovor, 0, odgovor.Length, SocketFlags.None, posiljalac);
            }
            catch (SocketException ex)
            {
                // WouldBlock nije greska, samo jos nema podataka
                if (ex.SocketErrorCode == SocketError.WouldBlock)
                    return;
                // Na primer ConnectionReset, kada se klijent ugasio pre odgovora
                Console.WriteLine("UDP greska: {0}", ex.SocketErrorCode);
            }
        }

        // Prijava menadzera ili zaposlenog, odgovor su podaci o TCP uticnici
        static string Prijavi(string poruka)
        {
            string[] delovi = poruka.Split(':');
            if (delovi.Length != 2 || delovi[1].Trim() == "")
                return "GRESKA:Neispravna prijava";

            if (delovi[0] == "MENADZER")
            {
                // Samo prva prijava dodaje praznu listu, ponovna ne brise postojecu
                if (!zadaci.ContainsKey(delovi[1]))
                    zadaci.Add(delovi[1], new List<ZadatakProjekta>());
            }
            else if (delovi[0] != "ZAPOSLENI")
            {
                return "GRESKA:Neispravna prijava";
            }

            return SERVER_IP + ":" + TCP_PORT;
        }

        // Zadaci menadzera koji su "Na cekanju" ili "U toku", i zavrseni koji imaju komentar
        static List<ZadatakProjekta> ZadaciZaPregled(string menadzer)
        {
            List<ZadatakProjekta> rezultat = new List<ZadatakProjekta>();
            if (!zadaci.ContainsKey(menadzer))
                return rezultat;

            foreach (ZadatakProjekta zadatak in zadaci[menadzer])
            {
                if (zadatak.Status != StatusZadatka.Zavrsen || !string.IsNullOrWhiteSpace(zadatak.Komentar))
                    rezultat.Add(zadatak);
            }
            return rezultat;
        }

        // ----------------------------- TCP -----------------------------

        static void PrihvatiKlijenta()
        {
            try
            {
                Socket prihvacena = tcpUticnica.Accept();
                prihvacena.Blocking = false;
                klijenti.Add(new Klijent { Uticnica = prihvacena });
                Console.WriteLine("Uspostavljena TCP veza: {0}", prihvacena.RemoteEndPoint);
            }
            catch (SocketException ex)
            {
                if (ex.SocketErrorCode == SocketError.WouldBlock)
                    return;
                Console.WriteLine("TCP greska: {0}", ex.SocketErrorCode);
            }
        }

        static void ObradiTcpPoruku(Klijent klijent)
        {
            byte[] bafer = new byte[BUFFER_SIZE];

            try
            {
                int brojBajtova = klijent.Uticnica.Receive(bafer);
                if (brojBajtova == 0)
                {
                    // Klijent je zatvorio vezu
                    PrekiniVezu(klijent);
                    return;
                }

                string odgovor;
                if (bafer[0] == 0)
                {
                    // Serijalizovan objekat pocinje bajtom 0, a tekst nikada
                    odgovor = DodajZadatak(klijent, bafer, brojBajtova);
                }
                else
                {
                    string poruka = Encoding.UTF8.GetString(bafer, 0, brojBajtova);
                    Console.WriteLine("TCP {0}: {1}", klijent.Uticnica.RemoteEndPoint, poruka);

                    if (klijent.Uloga == null)
                        odgovor = PrijaviTcp(klijent, poruka);
                    else if (klijent.Uloga == "MENADZER")
                        odgovor = PromeniPrioritet(klijent, poruka);
                    else if (poruka == "LISTA")
                    {
                        // Jedini odgovor koji nije tekst, nego serijalizovana lista
                        klijent.Uticnica.Send(Serijalizuj(ZadaciZaposlenog(klijent)));
                        return;
                    }
                    else
                        odgovor = PromeniStatus(klijent, poruka);
                }

                klijent.Uticnica.Send(Encoding.UTF8.GetBytes(odgovor));
            }
            catch (SocketException ex)
            {
                if (ex.SocketErrorCode == SocketError.WouldBlock)
                    return;
                Console.WriteLine("TCP greska: {0}", ex.SocketErrorCode);
                PrekiniVezu(klijent);
            }
        }

        // Prva TCP poruka je ista kao UDP prijava, da bi server znao cija je veza
        static string PrijaviTcp(Klijent klijent, string poruka)
        {
            string odgovor = Prijavi(poruka);
            if (odgovor.StartsWith("GRESKA"))
                return odgovor;

            string[] delovi = poruka.Split(':');
            klijent.Uloga = delovi[0];
            klijent.KorisnickoIme = delovi[1];
            return "OK";
        }

        static string DodajZadatak(Klijent klijent, byte[] bafer, int brojBajtova)
        {
            if (klijent.Uloga != "MENADZER")
                return "GRESKA:Samo menadzer dodaje zadatke";

            ZadatakProjekta zadatak = DeserijalizujZadatak(bafer, brojBajtova);
            if (zadatak == null)
                return "GRESKA:Neispravan zadatak";
            if (!IspravanTekst(zadatak.Naziv) || !IspravanTekst(zadatak.Zaposleni) || zadatak.Naziv == "LISTA")
                return "GRESKA:Neispravan naziv ili zaposleni";
            if (PostojiZadatak(zadatak.Naziv))
                return "GRESKA:Zadatak sa tim nazivom vec postoji";

            // Novi zadatak je uvek "Na cekanju"
            zadatak.Status = StatusZadatka.NaCekanju;
            zadaci[klijent.KorisnickoIme].Add(zadatak);
            Console.WriteLine("Dodat zadatak \"{0}\", menadzer {1}, zaposleni {2}",
                zadatak.Naziv, klijent.KorisnickoIme, zadatak.Zaposleni);
            return "OK";
        }

        // Poruka u formatu "[nazivZadatka]:[novi prioritet]"
        static string PromeniPrioritet(Klijent klijent, string poruka)
        {
            string[] delovi = poruka.Split(':');
            int noviPrioritet;
            if (delovi.Length != 2 || !int.TryParse(delovi[1], out noviPrioritet) || noviPrioritet < 1)
                return "GRESKA:Neispravna poruka";

            foreach (ZadatakProjekta zadatak in zadaci[klijent.KorisnickoIme])
            {
                if (zadatak.Naziv != delovi[0])
                    continue;

                if (zadatak.Status != StatusZadatka.NaCekanju || !zadatak.BlizuRoka())
                    return "GRESKA:Prioritet se menja samo zadatku na cekanju, dan ili dva do roka";
                if (noviPrioritet >= zadatak.Prioritet)
                    return "GRESKA:Veci prioritet znaci manji broj od trenutnog";

                zadatak.Prioritet = noviPrioritet;
                return "OK";
            }
            return "GRESKA:Zadatak ne postoji";
        }

        // Zadaci dodeljeni prijavljenom zaposlenom, od svih menadzera
        static List<ZadatakProjekta> ZadaciZaposlenog(Klijent klijent)
        {
            List<ZadatakProjekta> rezultat = new List<ZadatakProjekta>();
            foreach (List<ZadatakProjekta> lista in zadaci.Values)
            {
                foreach (ZadatakProjekta zadatak in lista)
                {
                    if (zadatak.Zaposleni == klijent.KorisnickoIme)
                        rezultat.Add(zadatak);
                }
            }

            // Rastuce, jer manji broj znaci veci prioritet
            rezultat.Sort((a, b) => a.Prioritet.CompareTo(b.Prioritet));
            return rezultat;
        }

        // Poruka "[naziv zadatka]" preuzima zadatak, a "[naziv zadatka]:Zavrsen" ga zavrsava, uz opcioni ":[komentar]"
        static string PromeniStatus(Klijent klijent, string poruka)
        {
            // Najvise tri dela, jer komentar sme da sadrzi dvotacku
            string[] delovi = poruka.Split(new[] { ':' }, 3);
            if (delovi.Length > 1 && delovi[1] != "Zavrsen")
                return "GRESKA:Neispravna poruka";

            foreach (ZadatakProjekta zadatak in ZadaciZaposlenog(klijent))
            {
                if (zadatak.Naziv != delovi[0])
                    continue;

                if (delovi.Length == 1)
                {
                    if (zadatak.Status != StatusZadatka.NaCekanju)
                        return "GRESKA:Zadatak nije na cekanju";
                    zadatak.Status = StatusZadatka.UToku;
                }
                else
                {
                    if (zadatak.Status != StatusZadatka.UToku)
                        return "GRESKA:Zadatak nije u toku";
                    zadatak.Status = StatusZadatka.Zavrsen;
                    if (delovi.Length == 3)
                        zadatak.Komentar = delovi[2];
                }
                return "OK";
            }
            return "GRESKA:Zadatak ne postoji";
        }

        static void PrekiniVezu(Klijent klijent)
        {
            Console.WriteLine("Prekinuta TCP veza: {0}", klijent.KorisnickoIme);
            try
            {
                klijent.Uticnica.Shutdown(SocketShutdown.Both);
            }
            catch (SocketException)
            {
                // Veza je vec prekinuta sa druge strane
            }
            klijent.Uticnica.Close();
            klijenti.Remove(klijent);
        }

        // --------------------------- Pomocne ---------------------------

        static bool IspravanTekst(string tekst)
        {
            return !string.IsNullOrWhiteSpace(tekst) && !tekst.Contains(":");
        }

        // Naziv je jedinstven na celom serveru, jer zaposleni salje samo naziv
        static bool PostojiZadatak(string naziv)
        {
            foreach (List<ZadatakProjekta> lista in zadaci.Values)
            {
                foreach (ZadatakProjekta zadatak in lista)
                {
                    if (zadatak.Naziv == naziv)
                        return true;
                }
            }
            return false;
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

        static ZadatakProjekta DeserijalizujZadatak(byte[] bafer, int brojBajtova)
        {
            try
            {
                using (MemoryStream ms = new MemoryStream(bafer, 0, brojBajtova))
                {
                    BinaryFormatter bf = new BinaryFormatter();
                    return bf.Deserialize(ms) as ZadatakProjekta;
                }
            }
            catch (Exception)
            {
                // Za ostecene podatke BinaryFormatter baca razlicite izuzetke, a server mora da nastavi rad
                return null;
            }
        }
    }
}

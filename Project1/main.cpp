#include <SFML/Graphics.hpp>
#include <vector>
#include <SFML/Network.hpp>
#include <iostream>
#include <string>
using namespace std;
class cell {
public:
	sf::RectangleShape rect;
	bool ship = false;
	bool found = false;
};
bool login(size_t *player) {
	string firstword;
	cout << "To play a game type:\\n'connect 192.168.0.1' or 'host'\\n";
	cin >> firstword;
	if (firstword == "host") {
		sf::TcpListener listener;
		// bind the listener to a port
		if (listener.listen(53000) != sf::Socket::Done)
		{
			cout << "Connection error.\n";
			return false;
		}

		// accept a new connection
		sf::TcpSocket client;
		if (listener.accept(client) != sf::Socket::Done)
		{
			cout << "Connection error.\n";
			return false;
		}
		cout << "Successfully became host\n";
		*player = 1;
	}
	else {
		*player = 2;
		string ip;
		cin >> ip;
		sf::TcpSocket socket;
		sf::Socket::Status status = socket.connect(ip, 53000);
		if (status != sf::Socket::Done)
		{
			cout << "Connection error.\n";
			return false;
		}
		cout << "Successfully became client\n";
	}
	return true;
}
int main()
{
	bool strategyphase = true, turnphase = false;
	size_t player, whosturn = 1;
	sf::TcpSocket socket, client;
	sf::TcpListener listener;
	//if (!login(&player)) return 0;
	string firstword;
	cout << "To play a game type:\\n'connect 192.168.0.1' or 'host'\\n";
	cin >> firstword;
	if (firstword == "host") {
		// bind the listener to a port
		if (listener.listen(53000) != sf::Socket::Done)
		{
			cout << "Connection error.\n";
			return 1;
		}

		// accept a new connection
		if (listener.accept(client) != sf::Socket::Done)
		{
			cout << "Connection error.\n";
			return 1;
		}
		cout << "Successfully became host\n";
		player = 1;
	}
	else {
		player = 2;
		string ip;
		cin >> ip;
		if (socket.connect(ip, 53000) != sf::Socket::Done)
		{
			cout << "Connection error.\n";
			return 1;
		}
		cout << "Successfully became client\n";
	}
	// single socket reference used for all send/receive, host or client
	sf::TcpSocket &netsock = (player == 1) ? client : socket;
	sf::RenderWindow window(sf::VideoMode(400, 806), "Battleship");
	window.clear(sf::Color::Black);
	sf::RectangleShape line(sf::Vector2f(400.f, 2.f));
	line.setPosition(0, 402);
	line.setFillColor(sf::Color::Red);
	cell homerects[10][10];
	cell awayrects[10][10];
	for (size_t i = 0; i < 10; i++) {
		for (size_t j = 0; j < 10; j++) {
			homerects[i][j].rect.setSize(sf::Vector2f(40, 40));
			homerects[i][j].rect.setPosition(i * 40, j * 40 + 406);
			homerects[i][j].rect.setOutlineColor(sf::Color::Black);
			homerects[i][j].rect.setOutlineThickness(2);
			awayrects[i][j].rect.setSize(sf::Vector2f(40, 40));
			awayrects[i][j].rect.setPosition(i * 40, j * 40);
			awayrects[i][j].rect.setOutlineColor(sf::Color::Black);
			awayrects[i][j].rect.setOutlineThickness(2);
			awayrects[i][j].found = false;
			homerects[i][j].found = false;
			homerects[i][j].ship = false;
			awayrects[i][j].ship = false;
		}
	}
	size_t placed = 1;
	size_t size = 5;
	const size_t totalShipCells = 17; // 5 + 4 + 3 + 3 + 2
	bool shipsSent = false, gameOver = false;
	size_t receivedShipCells = 0, myHits = 0, hitsOnMe = 0;
	while (window.isOpen())
	{
		// raw pixel position; grid indices derived without any % 10 wrap
		sf::Vector2i mpos = sf::Mouse::getPosition(window);
		int col = mpos.x / 40;
		int homeRow = (mpos.y >= 406) ? (mpos.y - 406) / 40 : -1;
		int awayRow = (mpos.y >= 0 && mpos.y < 400) ? mpos.y / 40 : -1;

		// single event poll; left clicks are captured here, not swallowed by a second poll
		sf::Event event;
		bool leftClicked = false;
		while (window.pollEvent(event))
		{
			if (event.type == sf::Event::Closed)
				window.close();
			if (event.type == sf::Event::MouseButtonPressed && event.mouseButton.button == sf::Mouse::Left)
				leftClicked = true;
		}

		// receive opponent packets: type 1 = ship placement, type 2 = attack
		sf::Packet packet;
		while (netsock.receive(packet))
		{
			sf::Uint8 type;
			if (packet >> type)
			{
				if (type == 1)
				{
					int x, y;
					while (packet >> x >> y)
					{
						if (x >= 0 && x < 10 && y >= 0 && y < 10)
							awayrects[x][y].ship = true;
						receivedShipCells++;
					}
				}
				else if (type == 2)
				{
					int x, y;
					while (packet >> x >> y)
					{
						if (x >= 0 && x < 10 && y >= 0 && y < 10 && !awayrects[x][y].found)
						{
							awayrects[x][y].found = true;
							if (awayrects[x][y].ship)
							{
								awayrects[x][y].rect.setFillColor(sf::Color::Red);
								hitsOnMe++;
							}
							else
								awayrects[x][y].rect.setFillColor(sf::Color::Yellow);
							// opponent just moved; it is now my turn
							whosturn = player;
						}
					}
				}
			}
			packet.clear();
		}
		if (receivedShipCells >= totalShipCells && !turnphase)
		{
			strategyphase = false;
			turnphase = true;
			cout << "Strategy Phase Ended\nTurn Phase Begins.\n";
		}

		if (strategyphase)
		{
			switch (placed) {
			case 1:
				size = 5;
				break;
			case 2:
				size = 4;
				break;
			case 3:
				size = 3;
				break;
			case 4:
				size = 3;
				break;
			case 5:
				size = 2;
				break;
			}
			char orientation = 'v';
			if (sf::Mouse::isButtonPressed(sf::Mouse::Right)) orientation = 'h';

			// validate placement: inside the grid, no wrap, no overlap
			bool valid = false;
			if (placed <= 5 && col >= 0 && col < 10 && homeRow >= 0 && homeRow < 10)
			{
				int endRow = (orientation == 'v') ? homeRow + (int)size - 1 : homeRow;
				int endCol = (orientation == 'h') ? col + (int)size - 1 : col;
				if (endRow < 10 && endCol < 10)
				{
					valid = true;
					for (size_t s = 0; s < size && valid; s++)
					{
						int r = (orientation == 'v') ? homeRow + (int)s : homeRow;
						int c = (orientation == 'h') ? col + (int)s : col;
						if (homerects[c][r].ship) valid = false;
					}
				}
			}

			// reset non-ship cells, then draw the ghost preview (blue = valid, red = out of bounds/overlap)
			for (size_t i = 0; i < 10; i++) {
				for (size_t j = 0; j < 10; j++) {
					if (!homerects[i][j].ship)
						homerects[i][j].rect.setFillColor(sf::Color::White);
				}
			}
			if (placed <= 5 && col >= 0 && col < 10 && homeRow >= 0 && homeRow < 10)
			{
				sf::Color preview = valid ? sf::Color::Blue : sf::Color::Red;
				for (size_t s = 0; s < size; s++)
				{
					int r = (orientation == 'v') ? homeRow + (int)s : homeRow;
					int c = (orientation == 'h') ? col + (int)s : col;
					if (r < 10 && c < 10)
						homerects[c][r].rect.setFillColor(preview);
				}
			}

			if (leftClicked && valid)
			{
				for (size_t s = 0; s < size; s++)
				{
					int r = (orientation == 'v') ? homeRow + (int)s : homeRow;
					int c = (orientation == 'h') ? col + (int)s : col;
					homerects[c][r].ship = true;
					homerects[c][r].rect.setFillColor(sf::Color::Blue);
				}
				placed++;
				if (placed == 6 && !shipsSent)
				{
					// send all ship coordinates in ONE typed packet (never the raw cell struct)
					sf::Packet out;
					sf::Uint8 type = 1;
					out.append(type);
					for (size_t i = 0; i < 10; i++) {
						for (size_t j = 0; j < 10; j++) {
							if (homerects[i][j].ship)
							{
								int x = (int)i, y = (int)j;
								out.append(x);
								out.append(y);
							}
						}
					}
					if (netsock.send(out) != sf::Socket::Done)
						cout << "Send error.\n";
					else
						cout << "Sent ship positions.\n";
					shipsSent = true;
				}
			}
		}
		else if (turnphase && !gameOver)
		{
			// attack only on my turn, only inside the away grid, only on un-attacked cells
			if (whosturn == player && leftClicked && col >= 0 && col < 10 && awayRow >= 0 && awayRow < 10 && !awayrects[col][awayRow].found)
			{
				awayrects[col][awayRow].found = true;
				if (awayrects[col][awayRow].ship)
				{
					awayrects[col][awayRow].rect.setFillColor(sf::Color::Red);
					myHits++;
				}
				else
					awayrects[col][awayRow].rect.setFillColor(sf::Color::Yellow);
				whosturn = (player == 1) ? 2 : 1;

				// tell the opponent about this attack
				sf::Packet out;
				sf::Uint8 type = 2;
				out.append(type);
				int x = col, y = awayRow;
				out.append(x);
				out.append(y);
				if (netsock.send(out) != sf::Socket::Done)
					cout << "Send error.\n";
			}
			if (myHits == totalShipCells)
			{
				cout << "You win!\n";
				gameOver = true;
			}
			else if (hitsOnMe == totalShipCells)
			{
				cout << "You lose.\n";
				gameOver = true;
			}
		}

		for (size_t i = 0; i < 10; i++) {
			for (size_t j = 0; j < 10; j++) {
				if (homerects[i][j].ship)
					homerects[i][j].rect.setFillColor(sf::Color::Blue);
				window.draw(homerects[i][j].rect);
				window.draw(awayrects[i][j].rect);
			}
		}
		window.draw(line);
		window.display();
	}
	return 0;
}

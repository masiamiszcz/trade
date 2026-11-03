# Trading Platform Frontend

**Engineering Thesis Project** - Modern trading platform built with React, TypeScript, and professional architecture.

## 🚀 Features

- **Modern React 19** with TypeScript
- **Professional Layout** with Header, Sidebar, Footer
- **Responsive Design** for all devices
- **Authentication System** with JWT tokens
- **Modular Architecture** with clean separation of concerns
- **REST API Integration** with backend services
- **Account activity ledger** with account management, simulated deposits/withdrawals, and internal transfers

## 🏗️ Architecture

```
src/
├── layout/          # Layout components (Header, Sidebar, Footer, MainLayout)
├── pages/           # Page components (Login, Register, Dashboard, etc.)
├── components/      # Reusable UI components
├── hooks/           # Custom React hooks
├── services/        # API services and utilities
├── types/           # TypeScript type definitions
└── utils/           # Helper functions and validators
```

## Account management and history

The account page loads its history from the authenticated backend account-history endpoint; it does not use mock transactions. The history includes completed balance changes from crypto and CFD trades, simulated deposits and withdrawals, internal transfers, and account opening balances. The migration records the current available balance of each existing funded account as the opening snapshot; it does not invent individual historical trades. Each entry includes the signed amount, currency, instrument when applicable, description, timestamp, and resulting balance.

Users can create up to five subaccounts, simulate deposits and withdrawals, and transfer between their own accounts. Cross-currency transfers require a live quote and a separate confirmation; the backend revalidates the quote and updates both account balances and history entries in one transaction. These cash operations are simulations and do not move real funds.

Apply the backend EF Core migration before using these features so the `AccountActivities` table and transfer conversion fields exist.

## 📋 Requirements

- Node.js 16+
- npm or yarn
- Backend API running on configured endpoint

## 🛠️ Installation

1. Clone the repository
2. Install dependencies:
   ```bash
   npm install
   ```
3. Start development server:
   ```bash
   npm start
   ```

## 📜 License

This project is licensed under the MIT License - see the [LICENSE](../LICENSE) file for details.

## 🎓 Academic Project

This application was developed as part of an engineering thesis project. All code is original and properly licensed.

## Available Scripts

In the project directory, you can run:

### `npm start`

Runs the app in the development mode.\
Open [http://localhost:3000](http://localhost:3000) to view it in the browser.

The page will reload if you make edits.\
You will also see any lint errors in the console.

### `npm test`

Launches the test runner in the interactive watch mode.\
See the section about [running tests](https://facebook.github.io/create-react-app/docs/running-tests) for more information.

### `npm run build`

Builds the app for production to the `build` folder.\
It correctly bundles React in production mode and optimizes the build for the best performance.

The build is minified and the filenames include the hashes.\
Your app is ready to be deployed!

See the section about [deployment](https://facebook.github.io/create-react-app/docs/deployment) for more information.

### `npm run eject`

**Note: this is a one-way operation. Once you `eject`, you can’t go back!**

If you aren’t satisfied with the build tool and configuration choices, you can `eject` at any time. This command will remove the single build dependency from your project.

Instead, it will copy all the configuration files and the transitive dependencies (webpack, Babel, ESLint, etc) right into your project so you have full control over them. All of the commands except `eject` will still work, but they will point to the copied scripts so you can tweak them. At this point you’re on your own.

You don’t have to ever use `eject`. The curated feature set is suitable for small and middle deployments, and you shouldn’t feel obligated to use this feature. However we understand that this tool wouldn’t be useful if you couldn’t customize it when you are ready for it.

## Learn More

You can learn more in the [Create React App documentation](https://facebook.github.io/create-react-app/docs/getting-started).

To learn React, check out the [React documentation](https://reactjs.org/).

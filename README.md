.NET RAG Document Intelligence



A Retrieval-Augmented Generation (RAG) application built with C#, .NET and AI-powered semantic search to extract information from PDF documents, generate embeddings, store vectors and retrieve relevant content based on natural-language questions.



Overview



This project demonstrates how to build a document intelligence solution using the RAG architecture.



Instead of sending entire documents to an AI model, the application processes documents into smaller chunks, converts them into vector embeddings, and retrieves the most relevant information when a user asks a question.



Key Features



PDF Document Processing – Extract text from PDF documents.



Text Chunking – Split large documents into manageable chunks.



Embedding Generation – Convert document chunks into numerical vector representations.



Vector Storage – Store and retrieve generated embeddings using JSON-based storage.



Semantic Search – Find relevant document sections based on the meaning of a question.



RAG Pipeline – Connect document retrieval with AI-powered question answering.



Source References – Display document names, page numbers and similarity scores for retrieved content.



Provider Abstraction – Use an embedding provider interface to separate embedding logic from the rest of the application.



Technology Stack



Technology



Purpose



C#



Application development



.NET



Application framework



PDF Processing



Document text extraction



Ollama



Local embedding and chat services



Vector Embeddings



Semantic representation of text



JSON



Vector storage



Semantic Search



Relevant document retrieval



Git / GitHub



Source control



Architecture



The application follows a Retrieval-Augmented Generation workflow.



flowchart TD

&#x20;   A\[PDF Documents] --> B\[PDF Text Extraction]

&#x20;   B --> C\[Text Chunking]

&#x20;   C --> D\[Embedding Generation]

&#x20;   D --> E\[Vector Storage]

&#x20;

&#x20;   F\[User Question] --> G\[Question Embedding]

&#x20;   G --> H\[Vector Search]

&#x20;   E --> H

&#x20;   H --> I\[Relevant Chunks]

&#x20;   I --> J\[AI Chat Service]

&#x20;   J --> K\[Answer with Sources]



Project Structure



DotNet-RAG-Document-Intelligence/

│

├── Models/

│   ├── DocumentChunk.cs

│   ├── EmbeddingResponse.cs

│   ├── IEmbeddingProvider.cs

│   ├── OllamaChatResponse.cs

│   ├── SearchResult.cs

│   ├── VectorRecord.cs

│   └── VectorSearchService.cs

│

├── Services/

│   ├── OllamaChatService.cs

│   ├── OllamaEmbeddingProvider.cs

│   ├── PdfReaderService.cs

│   ├── TextChunkingService.cs

│   └── VectorStoreService.cs

│

├── documents/

│   └── Your PDF documents

│

├── Program.cs

├── LargeDocumentRAG.csproj

├── LargeDocumentRAG.slnx

└── .gitignore



How RAG Works in This Project



1\. Document Ingestion



PDF documents are loaded and their text content is extracted, including page information.



2\. Text Chunking



Extracted text is divided into smaller chunks to make document retrieval more efficient.



3\. Embedding Generation



Each chunk is converted into a numerical vector using an embedding provider.



4\. Vector Storage



The generated vectors and associated document metadata are stored for later retrieval.



5\. Semantic Search



When a user submits a question, the application searches for document chunks with similar semantic meaning.



6\. AI-Powered Answer Generation



The retrieved content is used as context for generating an answer, with supporting document references.



Getting Started



Prerequisites



Windows, Linux or macOS



.NET SDK



Git



Ollama installed and configured for the local AI services



PDF documents for testing



Clone the Repository



git clone https://github.com/vamsimylu-dev/DotNet-RAG-Document-Intelligence.git



cd DotNet-RAG-Document-Intelligence



Add PDF Documents



Create a documents folder in the project directory and place your PDF documents inside it.



documents/

&#x20;   CompanyPolicy.pdf

&#x20;   TechnicalManual.pdf



PDF documents are excluded from Git tracking through .gitignore.



Run the Application



dotnet restore

dotnet build

dotnet run



Make sure the required Ollama services and models are configured according to the application settings before running the AI functionality.



Example Usage



Example question:



How many annual leave days does the company provide?



Example answer:



According to CompanyPolicy.pdf on Page 1,

full-time employees receive 28 days of

annual leave per calendar year.



The application also displays retrieved source chunks and their similarity scores.



Learning Objectives



This project demonstrates practical implementation of:



Retrieval-Augmented Generation (RAG)



Large PDF document processing



Text chunking and embedding generation



Vector-based semantic search



AI integration with C# and .NET



Separation of concerns and provider abstraction



Context retrieval and source attribution



Future Enhancements



Azure OpenAI embedding integration



Azure AI Search vector indexing



Advanced chunking strategies



Hybrid search (keyword + vector)



Metadata filtering



Support for large-scale document collections



ASP.NET Core Web API



Angular frontend



Docker deployment



RAG evaluation and retrieval quality monitoring



Author

Vamsi Krishna

Senior Full-Stack Software Engineer | .NET | C# | Angular | React | Azure | AI \& RAG
